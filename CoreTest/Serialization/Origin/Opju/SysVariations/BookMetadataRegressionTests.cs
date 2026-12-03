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
using System.Linq;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju.SysVariations
{
  /// <summary>Regression tests for folder metadata on worksheet books.</summary>
  public class BookMetadataRegressionTests
  {
    /// <summary>Reads the fixture containing several books in different folders.</summary>
    /// <returns>The bytes of the OPJU fixture.</returns>
    private static byte[] ReadFixture()
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfBooks", "OneBookOneSheetTwoColumns_3MoreBooks.opju");
      return File.ReadAllBytes(path);
    }

    /// <summary>Finds the last occurrence of a byte pattern.</summary>
    /// <param name="source">The byte sequence to search.</param>
    /// <param name="pattern">The byte sequence to locate.</param>
    /// <returns>The starting index of the last occurrence.</returns>
    private static int FindLast(byte[] source, byte[] pattern)
    {
      int offset = source.AsSpan().LastIndexOf(pattern);
      Assert.True(offset >= 0);
      return offset;
    }



    /// <summary>Verifies that folder entries resolve using window ordinals rather than book order.</summary>
    [Fact]
    public void FolderEntriesReferToWindowOrdinalsNotBookOrder()
    {
      var source = ReadFixture();
      int nested = FindLast(source, new byte[] { 0x80, 0x04, 0x81, 0x01, 0x02, 0x80, 0x00 });
      int root = FindLast(source, new byte[] { 0x80, 0x04, 0x81, 0x01, 0x03, 0x80, 0x00 });
      source[nested + 4] = 3;
      source[root + 4] = 2;
      using var stream = new MemoryStream(source);
      var parser = new OriginOpjuParser(stream);
      Assert.Equal(new[] { "Überlingen", "Überlingen", "", "Überlingen\\Grüezi" }, parser.Books.Select(book => book.FolderName));
      Assert.Equal(4, parser.Records.OfType<OriginOpjuParser.PngRecord>().Count());
    }


  }
}
