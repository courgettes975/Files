// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.IO;

namespace Files.App.Utils.Terminal
{
	/// <summary>
	/// A shell the integrated terminal can run.
	/// </summary>
	public sealed record TerminalShell(string Id, string Name, string CommandLine)
	{
		/// <summary>
		/// Lists the shells installed on this computer, most capable first.
		/// </summary>
		public static IReadOnlyList<TerminalShell> Detect()
		{
			var shells = new List<TerminalShell>();
			var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
			var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

			if (FindPwsh(programFiles) is { } pwsh)
				shells.Add(new("pwsh", "PowerShell 7", Quote(pwsh) + " -NoLogo"));

			var powershell = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
			if (File.Exists(powershell))
				shells.Add(new("powershell", "Windows PowerShell", Quote(powershell) + " -NoLogo"));

			var cmd = Path.Combine(system, "cmd.exe");
			shells.Add(new("cmd", Strings.TerminalShellCmd.GetLocalizedResource(), Quote(File.Exists(cmd) ? cmd : "cmd.exe")));

			// WSL starts in the Windows working directory on its own
			var wsl = Path.Combine(system, "wsl.exe");
			if (File.Exists(wsl))
				shells.Add(new("wsl", "WSL", Quote(wsl)));

			var bash = Path.Combine(programFiles, "Git", "bin", "bash.exe");
			if (File.Exists(bash))
				shells.Add(new("gitbash", "Git Bash", Quote(bash) + " --login -i"));

			return shells;
		}

		private static string? FindPwsh(string programFiles)
		{
			var installed = Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe");
			if (File.Exists(installed))
				return installed;

			foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
			{
				try
				{
					var candidate = Path.Combine(folder.Trim('"'), "pwsh.exe");
					if (File.Exists(candidate))
						return candidate;
				}
				catch (ArgumentException)
				{
				}
			}

			return null;
		}

		private static string Quote(string path)
			=> "\"" + path + "\"";
	}
}
