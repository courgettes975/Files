// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.ViewModels.Properties;

namespace Files.App.ViewModels.Previews
{
	/// <summary>3D model shown with three.js in a WebView2 (STL, OBJ, PLY, glTF, GLB, 3MF).</summary>
	public sealed partial class Model3DPreviewViewModel : BasePreviewModel
	{
		public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".stl", ".obj", ".ply", ".gltf", ".glb", ".3mf" };

		public Model3DPreviewViewModel(ListedItem item)
			: base(item)
		{
		}

		public static bool IsModelFile(string extension)
			=> Extensions.Contains(extension);

		public override Task<List<FileProperty>> LoadPreviewAndDetailsAsync()
			=> Task.FromResult(new List<FileProperty>());
	}
}
