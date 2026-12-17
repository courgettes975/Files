// Copyright (c) NEXUS
// Licensed under the MIT License.

using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using ConsoleCoord = Windows.Win32.System.Console.COORD;
using ConsoleHandle = Windows.Win32.System.Console.HPCON;

namespace Files.App.Utils.Terminal
{
	/// <summary>
	/// Runs a shell inside a Windows pseudo console (ConPTY) and exposes its input and output streams.
	/// </summary>
	public sealed unsafe class PseudoConsoleSession : IDisposable
	{
		private readonly Lock _lock = new();
		private readonly AnonymousPipeServerStream _input;
		private readonly AnonymousPipeServerStream _output;
		private ConsoleHandle _console;
		private HANDLE _process;
		private bool _disposed;

		/// <summary>Raised on a worker thread with raw UTF-8 output of the console.</summary>
		public event Action<byte[], int>? OutputReceived;

		/// <summary>Raised once, on a worker thread, when the shell process ends.</summary>
		public event Action<int>? Exited;

		public int ProcessId { get; }

		private PseudoConsoleSession(AnonymousPipeServerStream input, AnonymousPipeServerStream output, ConsoleHandle console, PROCESS_INFORMATION info)
		{
			_input = input;
			_output = output;
			_console = console;
			_process = info.hProcess;
			ProcessId = (int)info.dwProcessId;
		}

		/// <summary>
		/// Starts <paramref name="commandLine"/> in <paramref name="workingDirectory"/> with a console of the given size.
		/// </summary>
		public static PseudoConsoleSession Start(string commandLine, string? workingDirectory, int columns, int rows)
		{
			var input = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.None);
			var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None);
			ConsoleHandle console = default;
			LPPROC_THREAD_ATTRIBUTE_LIST attributes = default;
			void* attributeBuffer = null;

			try
			{
				ThrowIfFailed(PInvoke.CreatePseudoConsole(
					Size(columns, rows),
					(HANDLE)input.ClientSafePipeHandle.DangerousGetHandle(),
					(HANDLE)output.ClientSafePipeHandle.DangerousGetHandle(),
					0,
					&console));

				// The console holds its own duplicates of the client ends
				input.DisposeLocalCopyOfClientHandle();
				output.DisposeLocalCopyOfClientHandle();

				nuint size = 0;
				PInvoke.InitializeProcThreadAttributeList(default, 1, 0, &size);
				attributeBuffer = NativeMemory.Alloc(size);
				attributes = new LPPROC_THREAD_ATTRIBUTE_LIST(attributeBuffer);
				if (!PInvoke.InitializeProcThreadAttributeList(attributes, 1, 0, &size))
					throw new InvalidOperationException("InitializeProcThreadAttributeList failed: " + Marshal.GetLastPInvokeError());

				var consoleValue = console.Value;
				if (!PInvoke.UpdateProcThreadAttribute(attributes, 0, PInvoke.PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, (void*)consoleValue, (nuint)sizeof(nint), null, null))
					throw new InvalidOperationException("UpdateProcThreadAttribute failed: " + Marshal.GetLastPInvokeError());

				var startup = new STARTUPINFOEXW();
				startup.StartupInfo.cb = (uint)sizeof(STARTUPINFOEXW);
				// Keep the app's own standard handles away from the shell
				startup.StartupInfo.dwFlags = STARTUPINFOW_FLAGS.STARTF_USESTDHANDLES;
				startup.lpAttributeList = attributes;

				var info = new PROCESS_INFORMATION();
				var commandBuffer = (commandLine + '\0').ToCharArray();
				var directory = string.IsNullOrWhiteSpace(workingDirectory) || !Directory.Exists(workingDirectory) ? null : workingDirectory;

				fixed (char* command = commandBuffer)
				fixed (char* currentDirectory = directory)
				{
					if (!PInvoke.CreateProcess(
						default,
						new PWSTR(command),
						null,
						null,
						false,
						PROCESS_CREATION_FLAGS.EXTENDED_STARTUPINFO_PRESENT | PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT,
						null,
						new PCWSTR(currentDirectory),
						(STARTUPINFOW*)&startup,
						&info))
					{
						throw new InvalidOperationException("CreateProcess failed: " + Marshal.GetLastPInvokeError());
					}
				}

				PInvoke.CloseHandle(info.hThread);

				var session = new PseudoConsoleSession(input, output, console, info);
				session.StartWorkers();
				return session;
			}
			catch
			{
				if (console.Value != default)
					PInvoke.ClosePseudoConsole(console);

				input.Dispose();
				output.Dispose();
				throw;
			}
			finally
			{
				if (attributeBuffer is not null)
				{
					PInvoke.DeleteProcThreadAttributeList(attributes);
					NativeMemory.Free(attributeBuffer);
				}
			}
		}

		/// <summary>Sends text typed by the user to the shell.</summary>
		public void Write(string text)
		{
			if (_disposed || string.IsNullOrEmpty(text))
				return;

			var bytes = System.Text.Encoding.UTF8.GetBytes(text);
			try
			{
				lock (_lock)
				{
					_input.Write(bytes, 0, bytes.Length);
					_input.Flush();
				}
			}
			catch (IOException)
			{
				// The shell has exited
			}
			catch (ObjectDisposedException)
			{
			}
		}

		/// <summary>Changes the size of the console, in character cells.</summary>
		public void Resize(int columns, int rows)
		{
			lock (_lock)
			{
				if (!_disposed && _console.Value != default)
					PInvoke.ResizePseudoConsole(_console, Size(columns, rows));
			}
		}

		private void StartWorkers()
		{
			var reader = new Thread(ReadOutput) { IsBackground = true, Name = "NEXUS terminal output" };
			reader.Start();

			var process = _process;
			_ = Task.Run(() =>
			{
				// This worker owns the process handle and closes it once the shell has ended
				PInvoke.WaitForSingleObject(process, uint.MaxValue);
				uint code = 0;
				PInvoke.GetExitCodeProcess(process, &code);
				lock (_lock)
				{
					_process = default;
					PInvoke.CloseHandle(process);
				}

				Exited?.Invoke((int)code);
			});
		}

		private void ReadOutput()
		{
			var buffer = new byte[16384];
			try
			{
				while (true)
				{
					var read = _output.Read(buffer, 0, buffer.Length);
					if (read <= 0)
						break;

					OutputReceived?.Invoke(buffer, read);
				}
			}
			catch (IOException)
			{
			}
			catch (ObjectDisposedException)
			{
			}
		}

		public void Dispose()
		{
			ConsoleHandle console;
			lock (_lock)
			{
				if (_disposed)
					return;

				_disposed = true;
				console = _console;
				_console = default;
			}

			_input.Dispose();

			// ClosePseudoConsole can wait for pending output to be read, so the reader thread keeps draining it
			_ = Task.Run(() =>
			{
				if (console.Value != default)
					PInvoke.ClosePseudoConsole(console);

				_output.Dispose();

				Thread.Sleep(2000);
				lock (_lock)
				{
					// Still running after its console was closed
					if (_process.Value != default)
						PInvoke.TerminateProcess(_process, 1);
				}
			});
		}

		private static ConsoleCoord Size(int columns, int rows)
			=> new() { X = (short)Math.Clamp(columns, 2, 500), Y = (short)Math.Clamp(rows, 1, 300) };

		private static void ThrowIfFailed(HRESULT result)
		{
			if (result.Failed)
				Marshal.ThrowExceptionForHR(result.Value);
		}
	}
}
