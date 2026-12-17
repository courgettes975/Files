// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Buffers.Binary;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nexus.Preview.Cad;

namespace Nexus.Preview.Tests;

[TestClass]
public sealed class CadTests
{
	private const string Ifc = """
		ISO-10303-21;
		HEADER;
		FILE_DESCRIPTION(('ViewDefinition [CoordinationView]'),'2;1');
		FILE_NAME('maison.ifc','2026-12-17T10:00:00',('Richard'),('RLE'),'IfcOpenShell','Autodesk Revit 2026',$);
		FILE_SCHEMA(('IFC4'));
		ENDSEC;
		DATA;
		#1=IFCPROJECT('0YvctVUKr0kugbFTf53O9L',$,'Maison P\X2\00E9\X0\ssac',$,$,$,$,$,$);
		#2=IFCSITE('1',$,'Terrain',$,$,$,$,$,.ELEMENT.,$,$,$,$,$);
		#3=IFCBUILDING('2',$,'B\X\E2timent A',$,$,$,$,$,.ELEMENT.,$,$,$);
		#4=IFCBUILDINGSTOREY('3',$,'R+1',$,$,$,$,$,.ELEMENT.,3.);
		#5=IFCBUILDINGSTOREY('4',$,'RDC',$,$,$,$,$,.ELEMENT.,0.);
		#6=IFCWALLSTANDARDCASE('5',$,'Mur, ext''erieur',$,$,$,$,$,$);
		#7=IFCWALL('6',$,'Mur',$,$,$,$,$,
		  $);
		#8=IFCDOOR('7',$,'Porte',$,$,$,$,$,$,$,$,$,$);
		#9=IFCCARTESIANPOINT((0.,0.,0.));
		ENDSEC;
		END-ISO-10303-21;
		""";

	[TestMethod]
	public void ReadsIfcSummary()
	{
		var summary = IfcSummary.Read(new StringReader(Ifc));
		Assert.IsNotNull(summary);
		Assert.AreEqual("IFC4", summary.Schema);
		Assert.AreEqual("Autodesk Revit 2026", summary.Application);
		Assert.AreEqual("Richard", summary.Author);
		Assert.AreEqual("Maison Péssac", summary.ProjectName);
		Assert.AreEqual("Terrain", summary.SiteName);
		Assert.AreEqual("Bâtiment A", summary.BuildingName);
		CollectionAssert.AreEqual(new[] { "RDC", "R+1" }, summary.Storeys.Select(s => s.Name).ToArray());
		Assert.AreEqual(3d, summary.Storeys[1].Elevation);
		Assert.AreEqual(2, summary.Elements.Single(e => e.Key == "IfcWall").Value);
		Assert.AreEqual(1, summary.Elements.Single(e => e.Key == "IfcDoor").Value);
		Assert.AreEqual(9, summary.EntityCount);
		Assert.IsNull(IfcSummary.Read(new StringReader("pas un fichier IFC")));
	}

	[TestMethod]
	public void ReadsDwgVersionAndThumbnail()
	{
		// Header, then the preview section with one PNG entry.
		var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
		var file = new byte[0x200];
		Encoding.ASCII.GetBytes("AC1032").CopyTo(file, 0);
		const int preview = 0x100;
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x0D), preview);
		new byte[] { 0x1F, 0x25, 0x6D, 0x07, 0xD4, 0x36, 0x28, 0x28, 0x9D, 0x57, 0xCA, 0x3F, 0x9D, 0x44, 0x10, 0x2B }.CopyTo(file, preview);
		file[preview + 20] = 1;
		file[preview + 21] = 6;
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(preview + 22), 0x180);
		BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(preview + 26), png.Length);
		png.CopyTo(file, 0x180);

		var info = DwgInfo.Read(new MemoryStream(file));
		Assert.IsNotNull(info);
		Assert.AreEqual("2018-2026", info.Release);
		CollectionAssert.AreEqual(png, info.Thumbnail);

		Assert.IsNull(DwgInfo.Read(new MemoryStream(Encoding.ASCII.GetBytes("%PDF-1.4 ......"))));
		Assert.IsNull(DwgInfo.Read(new MemoryStream(Encoding.ASCII.GetBytes("AC1015")))?.Thumbnail);
	}
}
