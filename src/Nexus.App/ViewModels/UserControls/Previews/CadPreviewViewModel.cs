// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.Properties;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Media.Imaging;
using Nexus.Preview.Cad;
using System.Globalization;
using System.IO;

namespace Files.App.ViewModels.Previews
{
	/// <summary>One line of the CAD summary.</summary>
	public sealed record CadLine(string Label, string Value);

	/// <summary>Summary of a BIM or CAD file: IFC (project, storeys, elements) or DWG (version, embedded thumbnail).</summary>
	public sealed partial class CadPreviewViewModel : BasePreviewModel
	{
		public CadPreviewViewModel(ListedItem item)
			: base(item)
		{
		}

		public List<CadLine> Lines { get; } = [];

		private BitmapImage? _Thumbnail;
		public BitmapImage? Thumbnail { get => _Thumbnail; private set => SetProperty(ref _Thumbnail, value); }

		public bool HasThumbnail
			=> Thumbnail is not null;

		public override async Task<List<FileProperty>> LoadPreviewAndDetailsAsync()
		{
			var details = new List<FileProperty>();
			var token = LoadCancelledTokenSource.Token;
			if (Item.ItemPath is not { Length: > 0 } path)
				return details;

			try
			{
				if (string.Equals(Item.FileExtension, ".ifc", StringComparison.OrdinalIgnoreCase))
				{
					if (await Task.Run(() => IfcSummary.Read(path, token), token) is { } ifc)
						AddIfc(ifc, details);
				}
				else if (await Task.Run(() => DwgInfo.Read(path), token) is { } dwg)
				{
					Add(Strings.CadDwgVersion.GetLocalizedResource(), $"AutoCAD {dwg.Release} ({dwg.VersionCode})", "CadDwgVersion", details);
					if (dwg.Thumbnail is { } bytes)
					{
						await MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(async () =>
						{
							using var stream = new MemoryStream(bytes);
							var image = new BitmapImage();
							await image.SetSourceAsync(stream.AsRandomAccessStream());
							Thumbnail = image;
							OnPropertyChanged(nameof(HasThumbnail));
						});
					}
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
			{
				// Locked or removed file: keep the plain preview.
			}
			catch (Exception ex)
			{
				// A damaged or hostile file, or a thumbnail the Windows codecs do not read: keep the plain preview.
				App.Logger.LogDebug(ex, "CAD preview failed");
			}

			return details;
		}

		private void AddIfc(IfcSummary ifc, List<FileProperty> details)
		{
			Add(Strings.CadSchema.GetLocalizedResource(), ifc.Schema, "CadSchema", details);
			Add(Strings.CadProject.GetLocalizedResource(), ifc.ProjectName, "CadProject", details);
			Add(Strings.CadSite.GetLocalizedResource(), ifc.SiteName, "CadSite", details);
			Add(Strings.CadBuilding.GetLocalizedResource(), ifc.BuildingName, "CadBuilding", details);
			Add(Strings.CadApplication.GetLocalizedResource(), ifc.Application, "CadApplication", details);
			Add(Strings.CadAuthor.GetLocalizedResource(), ifc.Author, "CadAuthor", details);

			var storeys = string.Join(", ", ifc.Storeys.Select(s => s.Elevation is { } elevation
				? $"{s.Name} ({elevation.ToString("0.##", CultureInfo.CurrentCulture)})"
				: s.Name));
			Add(Strings.CadStoreys.GetLocalizedResource(), storeys, "CadStoreys", details);

			foreach (var element in ifc.Elements)
				Lines.Add(new(element.Key, element.Value.ToString("N0", CultureInfo.CurrentCulture)));

			Add(Strings.CadEntities.GetLocalizedResource(), ifc.EntityCount.ToString("N0", CultureInfo.CurrentCulture), "CadEntities", details);
		}

		private void Add(string label, string value, string resource, List<FileProperty> details)
		{
			if (string.IsNullOrWhiteSpace(value))
				return;

			Lines.Add(new(label, value));
			details.Add(GetFileProperty(resource, value));
		}
	}
}
