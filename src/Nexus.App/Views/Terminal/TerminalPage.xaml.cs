// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Utils.Terminal;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Text;
using Windows.Storage;

namespace Files.App.Views.Terminal
{
	/// <summary>
	/// Integrated terminal: a shell in a pseudo console, drawn by xterm.js in a web view.
	/// </summary>
	public sealed partial class TerminalPage : Page, IDisposable
	{
		private const string ShellSetting = "NEXUS.Terminal.Shell";
		private const string HostName = "terminal.nexus";

		private readonly Lock _outputLock = new();
		private readonly StringBuilder _pendingOutput = new();
		private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
		private readonly IReadOnlyList<TerminalShell> _shells;
		private PseudoConsoleSession? _session;
		private TerminalShell? _shell;
		private string? _folder;
		private int _columns = 120;
		private int _rows = 30;
		private bool _flushQueued;
		private bool _webReady;
		private bool _exited;
		private bool _disposed;

		public FrameworkElement TitleBarElement
			=> WindowTitleBar;

		/// <summary>Raised when the shell ends, with the title to show.</summary>
		public event EventHandler<string>? TitleChanged;

		public TerminalPage()
		{
			InitializeComponent();

			// The picker shows plain names; the index maps back to the shell
			_shells = TerminalShell.Detect();
			ShellPicker.ItemsSource = _shells.Select(s => s.Name).ToList();
			var saved = ApplicationData.Current.LocalSettings.Values[ShellSetting] as string;
			_shell = _shells.FirstOrDefault(s => s.Id == saved) ?? _shells.FirstOrDefault();
			ShellPicker.SelectedIndex = _shell is null ? -1 : IndexOf(_shell);
		}

		/// <summary>Sets the folder the shell starts in.</summary>
		public void Start(string? folder)
		{
			_folder = Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			FolderText.Text = _folder;
			UpdateTitle();
		}

		private async void Page_Loaded(object sender, RoutedEventArgs e)
		{
			if (Web.CoreWebView2 is not null)
				return;

			try
			{
				await Web.EnsureCoreWebView2Async(await WebViewEnvironment.GetAsync());
				if (Web.CoreWebView2 is not { } core)
					return;

				core.Settings.AreDevToolsEnabled = false;
				core.Settings.IsStatusBarEnabled = false;
				core.Settings.IsZoomControlEnabled = false;
				core.Settings.AreBrowserAcceleratorKeysEnabled = false;
				core.SetVirtualHostNameToFolderMapping(
					HostName,
					Path.Combine(AppContext.BaseDirectory, "Assets", "Terminal"),
					CoreWebView2HostResourceAccessKind.DenyCors);
				core.WebMessageReceived += Core_WebMessageReceived;

				var theme = ActualTheme == ElementTheme.Light ? "light" : "dark";
				Web.Source = new Uri($"https://{HostName}/index.html?theme={theme}");
			}
			catch (Exception ex)
			{
				ShowError(ex);
			}
		}

		private void Core_WebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
		{
			string message;
			try
			{
				message = args.TryGetWebMessageAsString();
			}
			catch (ArgumentException)
			{
				return;
			}

			if (message.StartsWith("i:", StringComparison.Ordinal))
			{
				var text = message[2..];
				if (_exited)
				{
					// Enter starts the shell again once it has ended
					if (text == "\r")
						StartSession();
				}
				else
				{
					_session?.Write(text);
				}
			}
			else if (message.StartsWith("r:", StringComparison.Ordinal))
			{
				var parts = message[2..].Split(',');
				if (parts.Length != 2 || !int.TryParse(parts[0], out var columns) || !int.TryParse(parts[1], out var rows))
					return;

				_columns = columns;
				_rows = rows;
				if (!_webReady)
				{
					_webReady = true;
					StartSession();
				}
				else
				{
					_session?.Resize(columns, rows);
				}
			}
		}

		private void StartSession()
		{
			if (_disposed || _shell is null)
				return;

			StopSession();
			_exited = false;
			lock (_outputLock)
				_decoder.Reset();

			// Clear the screen of a previous shell
			Post("\u001bc");

			if (_shell.Id == "gitbash")
				Environment.SetEnvironmentVariable("CHERE_INVOKING", "1");

			try
			{
				var session = PseudoConsoleSession.Start(_shell.CommandLine, _folder, _columns, _rows);
				session.OutputReceived += Session_OutputReceived;
				session.Exited += code => DispatcherQueue.TryEnqueue(() => Session_Exited(session, code));
				_session = session;
				UpdateTitle();
			}
			catch (Exception ex)
			{
				_exited = true;
				Post("\u001b[31m" + ex.Message + "\u001b[0m\r\n");
			}
		}

		private void StopSession()
		{
			var session = _session;
			_session = null;
			if (session is null)
				return;

			session.OutputReceived -= Session_OutputReceived;
			session.Dispose();
		}

		private void Session_OutputReceived(byte[] buffer, int count)
		{
			lock (_outputLock)
			{
				var chars = new char[_decoder.GetCharCount(buffer, 0, count)];
				_decoder.GetChars(buffer, 0, count, chars, 0);
				_pendingOutput.Append(chars);
				if (_flushQueued)
					return;

				_flushQueued = true;
			}

			// Output is sent in batches so a fast command does not flood the UI thread
			DispatcherQueue.TryEnqueue(FlushOutput);
		}

		private void FlushOutput()
		{
			string text;
			lock (_outputLock)
			{
				text = _pendingOutput.ToString();
				_pendingOutput.Clear();
				_flushQueued = false;
			}

			Post(text);
		}

		private void Session_Exited(PseudoConsoleSession session, int code)
		{
			if (!ReferenceEquals(session, _session))
				return;

			_exited = true;
			StopSession();
			Post("\r\n\u001b[90m" + string.Format(Strings.TerminalExited.GetLocalizedResource(), code) + "\u001b[0m\r\n");
			UpdateTitle();
		}

		private void Post(string text)
		{
			if (text.Length == 0 || _disposed)
				return;

			try
			{
				Web.CoreWebView2?.PostWebMessageAsString(text);
			}
			catch (Exception)
			{
				// The web view is closing
			}
		}

		private void ShellPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			var index = ShellPicker.SelectedIndex;
			if (index < 0 || index >= _shells.Count || _shells[index] == _shell)
				return;

			var shell = _shells[index];

			_shell = shell;
			ApplicationData.Current.LocalSettings.Values[ShellSetting] = shell.Id;
			if (_webReady)
				StartSession();
		}

		private void Restart_Click(object sender, RoutedEventArgs e)
		{
			if (_webReady)
				StartSession();

			Web.Focus(FocusState.Programmatic);
		}

		private void NewWindow_Click(object sender, RoutedEventArgs e)
			=> TerminalWindow.Show(_folder);

		private void UpdateTitle()
		{
			var folderName = string.IsNullOrEmpty(_folder) ? string.Empty : Path.GetFileName(_folder.TrimEnd(Path.DirectorySeparatorChar));
			if (string.IsNullOrEmpty(folderName))
				folderName = _folder ?? string.Empty;

			var title = string.Format(Strings.TerminalWindowTitle.GetLocalizedResource(), _shell?.Name ?? string.Empty, folderName);
			TitleText.Text = title;
			TitleChanged?.Invoke(this, title);
		}

		private int IndexOf(TerminalShell shell)
		{
			for (var i = 0; i < _shells.Count; i++)
				if (_shells[i] == shell)
					return i;

			return -1;
		}

		private void ShowError(Exception ex)
		{
			Web.Visibility = Visibility.Collapsed;
			ErrorText.Text = Strings.TerminalWebViewError.GetLocalizedResource() + Environment.NewLine + ex.Message;
			ErrorText.Visibility = Visibility.Visible;
		}

		public void Dispose()
		{
			if (_disposed)
				return;

			StopSession();
			_disposed = true;
			if (Web.CoreWebView2 is { } core)
				core.WebMessageReceived -= Core_WebMessageReceived;

			Web.Close();
		}
	}
}
