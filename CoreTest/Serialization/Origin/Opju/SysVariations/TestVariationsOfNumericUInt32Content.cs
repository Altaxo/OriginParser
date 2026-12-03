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
using Xunit;

namespace Altaxo.Serialization.Origin.Opju.SysVariations
{
  /// <summary>Tests decoding of unsigned 32-bit integer worksheet values.</summary>
  public class TestVariationsOfNumericUInt32Content
  {
    /// <summary>Checks decoded values and row offsets for unsigned 32-bit integer columns.</summary>
    [Theory]
    [InlineData("OneBookOneSheetOneColumn.opju", 0, new uint[] { })]
    [InlineData("OneBookOneSheetOneColumn_5RowsAt14.opju", 14, new uint[] { 4294967294, 4294967295, 0, 1, 2 })]
    [InlineData("OneBookOneSheetOneColumn_5RowsAt34.opju", 34, new uint[] { 1, 2, 3, 4, 5 })]
    [InlineData("OneBookOneSheetOneColumn_6xConstAt0.opju", 0, new uint[] { 41001234, 41001234, 41001234, 41001234, 41001234, 41001234 })]
    [InlineData("OneBookOneSheetOneColumn_10RowsAt0.opju", 0, new uint[] { 1, 2, 3, 4, 5, 4294967295, 4294967294, 4294967293, 4294967292, 4294967291 })]
    public void ExpectContent(string shortFileName, int start, uint[] expectedContent)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumericUInt32Content", shortFileName);
      using var stream = File.OpenRead(path);
      var parser = new OriginOpjuParser(stream);
      Assert.Equal("4.3683", parser.FormatVersion);

      Assert.Single(parser.Books);
      var book = parser.Books[0];
      Assert.Equal("Book1", book.Name);
      Assert.Equal("Ößberg", book.LongName);
      Assert.Equal("Meßfolder", book.FolderName);

      Assert.Single(book.Sheets); // with one sheet inside
      var sheet = book.Sheets[0];
      Assert.Equal("Äalesund", sheet.Name);

      Assert.Single(sheet.Columns); // with the expected number of columns
      var column = sheet.Columns[0];
      Assert.Equal("A", column.Name); // the columns short names are expected to be A, B, C, D, E, F, G, H, I for the first 9 columns
      Assert.Equal(ValueType.Numeric, column.ValueType); // the expected column types are checked
      Assert.Equal(DeserializedDataType.UInt32, column.DeserializedDataType); // the expected column types are checked
      Assert.Equal(SpreadColumnType.X, column.ColumnType);
      Assert.Equal(6.7, column.Width, 1E-6); // the columns width is expected to be 6.7 for all columns
      Assert.Empty(column.LongName);
      Assert.Empty(column.Unit);
      Assert.Empty(column.Comment);

      Assert.NotNull(column.Data);
      Assert.True(column.Data.Count >= expectedContent.Length + start, $"Expected at least {expectedContent.Length} decoded rows, got {column.Data.Count}.");

      // The rows befor the start index are 0 (because empty is not possible for this DeserializedDataType)
      for (int row = 0; row < start; row++)
      {
        var actual = column.Data[row];
        Assert.True(actual.IsDouble, $"Row {row}: expected a numeric value.");
        Assert.Equal(0.0, actual.AsDouble(), 1e-7);
      }


      for (int i = 0, row = start; i < expectedContent.Length; i++, row++)
      {
        var actual = column.Data[row];
        Assert.True(actual.IsDouble, $"Row {row}: expected a numeric value.");
        Assert.Equal((double)expectedContent[i], actual.AsDouble(), 1e-7);
      }

      for (int row = start + expectedContent.Length; row < column.Data.Count; row++)
      {
        var actual = column.Data[row];

        Assert.True(actual.IsEmpty || (actual.IsDouble && double.IsNaN(actual.AsDouble())),
            $"Row {row}: expected an empty cell, but is {actual}.");
      }
    }
  }
}
