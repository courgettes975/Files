// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.IO;
using System.Reflection;
using Windows.ApplicationModel;
using Windows.Storage;

namespace Files.Storage
{
	/// <summary>
	/// Where the app keeps its data and settings: the package storage when NEXUS is installed (MSIX),
	/// a "Data" folder next to the executable when it runs as the portable version.
	/// </summary>
	public static class AppStorage
	{
		private static readonly Lazy<bool> isPortable = new(DetectPortable);
		private static readonly Lazy<IDictionary<string, object>> portableSettings = new(() => new PortableSettings(Path.Combine(DataRoot, "settings.json")));

		/// <summary>True when the app runs without package identity (portable version).</summary>
		public static bool IsPortable
			=> isPortable.Value;

		/// <summary>Root of the portable data: "Data" next to the executable.</summary>
		public static string DataRoot
			=> Path.Combine(AppContext.BaseDirectory, "Data");

		public static string LocalFolderPath
			=> IsPortable ? Ensure(Path.Combine(DataRoot, "Local")) : ApplicationData.Current.LocalFolder.Path;

		public static string LocalCacheFolderPath
			=> IsPortable ? Ensure(Path.Combine(DataRoot, "Cache")) : ApplicationData.Current.LocalCacheFolder.Path;

		public static string RoamingFolderPath
			=> IsPortable ? Ensure(Path.Combine(DataRoot, "Roaming")) : ApplicationData.Current.RoamingFolder.Path;

		public static string TemporaryFolderPath
			=> IsPortable ? Ensure(Path.Combine(Path.GetTempPath(), "NEXUS-Portable")) : ApplicationData.Current.TemporaryFolder.Path;

		/// <summary>Simple settings (bool, numbers, strings), shared by all the app's processes.</summary>
		public static IDictionary<string, object> LocalSettings
			=> IsPortable ? portableSettings.Value : ApplicationData.Current.LocalSettings.Values;

		/// <summary>Package name, or "NEXUS.Portable".</summary>
		public static string PackageName
			=> IsPortable ? PortableName : Package.Current.Id.Name;

		/// <summary>Package family name, or "NEXUS.Portable".</summary>
		public static string PackageFamilyName
			=> IsPortable ? PortableName : Package.Current.Id.FamilyName;

		/// <summary>Publisher id of the package, or an empty string.</summary>
		public static string PackagePublisherId
			=> IsPortable ? string.Empty : Package.Current.Id.PublisherId;

		/// <summary>Package version, or the assembly version of the portable executable.</summary>
		public static PackageVersion PackageVersion
			=> IsPortable ? portableVersion.Value : Package.Current.Id.Version;

		public static string DisplayName
			=> IsPortable ? "NEXUS" : Package.Current.DisplayName;

		/// <summary>Folder of the installed package, or of the portable executable.</summary>
		public static string InstalledPath
			=> IsPortable ? Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) : Package.Current.InstalledPath;

		private const string PortableName = "NEXUS.Portable";

		private static readonly Lazy<PackageVersion> portableVersion = new(() =>
		{
			var version = (Assembly.GetEntryAssembly() ?? typeof(AppStorage).Assembly).GetName().Version ?? new Version(1, 0);
			return new PackageVersion
			{
				Major = (ushort)Math.Max(0, version.Major),
				Minor = (ushort)Math.Max(0, version.Minor),
				Build = (ushort)Math.Max(0, version.Build),
				Revision = (ushort)Math.Max(0, version.Revision),
			};
		});

		public static async Task<StorageFolder> GetLocalFolderAsync()
			=> IsPortable ? await StorageFolder.GetFolderFromPathAsync(LocalFolderPath) : ApplicationData.Current.LocalFolder;

		public static async Task<StorageFolder> GetLocalCacheFolderAsync()
			=> IsPortable ? await StorageFolder.GetFolderFromPathAsync(LocalCacheFolderPath) : ApplicationData.Current.LocalCacheFolder;

		public static async Task<StorageFolder> GetRoamingFolderAsync()
			=> IsPortable ? await StorageFolder.GetFolderFromPathAsync(RoamingFolderPath) : ApplicationData.Current.RoamingFolder;

		private static bool DetectPortable()
		{
			try
			{
				_ = Windows.ApplicationModel.Package.Current.Id;
				return false;
			}
			catch (InvalidOperationException)
			{
				// APPMODEL_ERROR_NO_PACKAGE: the process has no package identity.
				return true;
			}
		}

		private static string Ensure(string folder)
		{
			Directory.CreateDirectory(folder);
			return folder;
		}
	}
}
