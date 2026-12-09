#region Copyright

/////////////////////////////////////////////////////////////////////////////
//    Altaxo:  a data processing and data plotting program
//    Copyright (C) 2002-2026 Dr. Dirk Lellinger
//
//    This program is free software; you can redistribute it and/or modify
//    it under the terms of the GNU General Public License as published by
//    the Free Software Foundation; either version 2 of the License, or
//    (at your option) any later version.
//
//    This program is distributed in the hope that it will be useful,
//    but WITHOUT ANY WARRANTY; without even the implied warranty of
//    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//    GNU General Public License for more details.
//
//    You should have received a copy of the GNU General Public License
//    along with this program; if not, write to the Free Software
//    Foundation, Inc., 675 Mass Ave, Cambridge, MA 02139, USA.
//
/////////////////////////////////////////////////////////////////////////////

#endregion Copyright

using System;
using System.IO;
using System.Text;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  /// <summary>Checks application and template marker variants observed in external projects.</summary>
  public class WindowApplicationMarkerCorpusTests
  {
    /// <summary>Graph template markers identify a graph, including the observed casing variants.</summary>
    [Theory]
    [InlineData("LINE")]
    [InlineData("Scatter")]
    [InlineData("SCATTER")]
    [InlineData("Line")]
    [InlineData("Column")]
    public void GraphTemplateMarkersIdentifyGraphs(string template)
    {
      var parser = new OriginOpjuParser();
      var window = CreateWindow(Marker(0x81, Encoding.ASCII.GetBytes(template)));
      parser.ParseWindowRecordToDOM(window);
      var graph = Assert.Single(parser.Graphs);
      Assert.Equal("Window1", graph.Name);
      Assert.Empty(parser.Books);
      Assert.Empty(parser.Matrices);
    }

    /// <summary>Some projects use tag 80 for the complete template name.</summary>
    [Theory]
    [InlineData("LINE")]
    [InlineData("SCATTER")]
    public void AlternateTagTemplateIdentifiesGraph(string template)
    {
      var parser = new OriginOpjuParser();
      parser.ParseWindowRecordToDOM(CreateWindow(Marker(0x80, Encoding.ASCII.GetBytes(template))));
      Assert.Equal("Window1", Assert.Single(parser.Graphs).Name);
      Assert.Empty(parser.Books);
      Assert.Empty(parser.Matrices);
    }

    /// <summary>Some descriptions combine the LineSymb template and settings into one child.</summary>
    [Theory]
    [InlineData("LINESYMB")]
    [InlineData("LineSymb")]
    public void CombinedTemplateAndSettingsIdentifyGraph(string template)
    {
      byte[] payload = [.. Encoding.ASCII.GetBytes(template), 0, 0, 0xE8, 3, 0x46, 0, 0, 0x64, 0, 0, 0x58, 2, 0x58, 2];
      var parser = new OriginOpjuParser();
      parser.ParseWindowRecordToDOM(CreateWindow(Marker(0x81, payload)));
      Assert.Equal("Window1", Assert.Single(parser.Graphs).Name);
      Assert.Empty(parser.Books);
      Assert.Empty(parser.Matrices);
    }

    /// <summary>The mixed-case application name retains the existing worksheet/matrix prefix distinction.</summary>
    [Theory]
    [InlineData(0x05, 0x04, true)]
    [InlineData(0x04, 0x03, false)]
    public void MixedCaseApplicationMarkerPreservesWindowKind(byte first, byte third, bool worksheet)
    {
      byte[] payload = [first, 0, third, 0, 2, 0x11, 0x11, .. Encoding.ASCII.GetBytes("Origin")];
      var parser = new OriginOpjuParser();
      parser.ParseWindowRecordToDOM(CreateWindow(Marker(0x83, payload)));
      if (worksheet)
      {
        Assert.Equal("Window1", Assert.Single(parser.Books).Name);
        Assert.Empty(parser.Matrices);
      }
      else
      {
        Assert.Equal("Window1", Assert.Single(parser.Matrices).Name);
        Assert.Empty(parser.Books);
      }
      Assert.Empty(parser.Graphs);
    }

    /// <summary>A child that carries neither the sequence of the application name nor the shape of a template is rejected.</summary>
    [Fact]
    public void SimilarButUnrecognizedMarkerShapesAreRejected()
    {
      var parser = new OriginOpjuParser();

      // The three bytes that introduce the application name have to stand directly behind the short prefix.
      byte[] shifted = [0, 0, 4, 0, 0, 2, 0x11, 0x12, .. "Origin"u8];
      var missing = Assert.Throws<InvalidDataException>(() => parser.ParseWindowRecordToDOM(CreateWindow(Marker(0x83, shifted))));
      Assert.Contains("application marker", missing.Message);

      // The extended template form needs the two flag bytes in front of the name.
      byte[] withoutFlags = [0x20, 0x19, 0x3B, 0x13, 0, 0, 0x17, 0x01, .. "Line"u8];
      var unknown = Assert.Throws<InvalidDataException>(() => parser.ParseWindowRecordToDOM(CreateWindow(Marker(0x82, withoutFlags))));
      Assert.Contains("application marker", unknown.Message);
      Assert.Empty(parser.Graphs);
      Assert.Empty(parser.Books);
    }

    /// <summary>A name behind a tag that carries neither the application nor the extended template form is not classified.</summary>
    [Theory]
    [InlineData(0x82, "LINE")]
    [InlineData(0x83, "LINE")]
    [InlineData(0x85, "LINE")]
    public void UnrecognizedTemplateIsRejected(byte tag, string payload)
    {
      var parser = new OriginOpjuParser();
      var error = Assert.Throws<InvalidDataException>(() => parser.ParseWindowRecordToDOM(CreateWindow(Marker(tag, Encoding.ASCII.GetBytes(payload)))));
      Assert.Contains("application marker", error.Message);
      Assert.Empty(parser.Graphs);
    }

    /// <summary>Distinct recognized application markers remain an error rather than selecting one arbitrarily.</summary>
    [Fact]
    public void DuplicateApplicationMarkersAreRejected()
    {
      var parser = new OriginOpjuParser();
      var error = Assert.Throws<InvalidDataException>(() => parser.ParseWindowRecordToDOM(CreateWindow(
        Marker(0x83, [0x05, 0, 0x04, 0, 2, 0x11, 0x11, .. "ORIGIN"u8]),
        Marker(0x82, [0x05, 0, 0x04, 0, 2, 0x11, 0x11, .. "Origin"u8]))));
      Assert.Contains("more than once", error.Message);
      Assert.Empty(parser.Graphs);
    }

    private static OriginOpjuParser.TLVRecord Marker(byte tag, byte[] payload) => new() { Offset = 10, Tag = tag, Payload = payload };

    private static OriginOpjuParser.WindowRecord CreateWindow(params OriginOpjuParser.IRecord[] children) => new()
    {
      Offset = 0, Tag = 0x80, Payload = Array.Empty<byte>(), SubHeader = Array.Empty<byte>(),
      DeclaredLength = 1, ContentEnd = 0, Name = "Window1", Children = children
    };
  }
}
