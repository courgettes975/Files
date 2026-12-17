// Copyright (c) NEXUS
// Licensed under the MIT License.

using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Files.App.Utils.Terminal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Nexus.Terminal.Tests
{
	[TestClass]
	public sealed class PseudoConsoleSessionTests
	{
		private static readonly string Cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");

		[TestMethod]
		public async Task RunsCommandAndReportsExitCode()
		{
			var (output, code) = await RunAsync("\"" + Cmd + "\" /c echo NEXUS_OK& exit /b 3", null, null);

			StringAssert.Contains(output, "NEXUS_OK");
			Assert.AreEqual(3, code);
		}

		[TestMethod]
		public async Task StartsInWorkingDirectory()
		{
			var folder = Path.Combine(Path.GetTempPath(), "nexus-term-" + Guid.NewGuid().ToString("N")[..8]);
			Directory.CreateDirectory(folder);
			try
			{
				var (output, _) = await RunAsync("\"" + Cmd + "\" /c cd", folder, null);
				StringAssert.Contains(Flatten(output), Path.GetFileName(folder));
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public async Task SendsTypedInput()
		{
			var (output, code) = await RunAsync("\"" + Cmd + "\" /q /k", null, "echo TYPED_%COMPUTERNAME:~0,0%OK\rexit 0\r");

			StringAssert.Contains(output, "TYPED_OK");
			Assert.AreEqual(0, code);
		}

		[TestMethod]
		public async Task DisposeEndsRunningShell()
		{
			var exited = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
			var session = PseudoConsoleSession.Start("\"" + Cmd + "\" /q /k", null, 80, 25);
			session.Exited += code => exited.TrySetResult(code);
			session.Resize(100, 30);
			session.Dispose();

			var finished = await Task.WhenAny(exited.Task, Task.Delay(TimeSpan.FromSeconds(15)));
			Assert.AreSame(exited.Task, finished, "The shell kept running after Dispose.");
		}

		private static async Task<(string Output, int Code)> RunAsync(string commandLine, string? folder, string? input)
		{
			var output = new StringBuilder();
			var decoder = Encoding.UTF8.GetDecoder();
			var exited = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

			using var session = PseudoConsoleSession.Start(commandLine, folder, 120, 30);
			session.OutputReceived += (buffer, count) =>
			{
				lock (output)
				{
					var chars = new char[decoder.GetCharCount(buffer, 0, count)];
					decoder.GetChars(buffer, 0, count, chars, 0);
					output.Append(chars);
				}
			};
			session.Exited += code => exited.TrySetResult(code);

			if (input is not null)
			{
				await Task.Delay(500);
				session.Write(input);
			}

			var finished = await Task.WhenAny(exited.Task, Task.Delay(TimeSpan.FromSeconds(20)));
			Assert.AreSame(exited.Task, finished, "The shell did not end in time.");

			// Let the last output arrive
			await Task.Delay(300);
			lock (output)
				return (output.ToString(), exited.Task.Result);
		}

		// Removes escape sequences and line breaks the console adds when it wraps long paths
		private static string Flatten(string text)
			=> System.Text.RegularExpressions.Regex.Replace(text, @"\x1b\[[0-9;?]*[A-Za-z]|\x1b\][^\x07]*\x07|\r|\n", string.Empty);
	}
}
