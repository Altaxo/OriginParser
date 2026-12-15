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
  /// <summary>Tests parsing of worksheet spread-column designations.</summary>
  public class TestVariationsOfSpreadColumnType
  {
    /// <summary>Checks that each dataset retains its expected worksheet column designation.</summary>
    [Theory]
    [InlineData("OneBookOneSheetThreeDoubleColumns_Ignore_Y_Y.opju", SpreadColumnType.Ignore, SpreadColumnType.Y, SpreadColumnType.Y)]
    [InlineData("OneBookOneSheetThreeDoubleColumns_X_XErr_Y.opju", SpreadColumnType.X, SpreadColumnType.XErr, SpreadColumnType.Y)]
    [InlineData("OneBookOneSheetThreeDoubleColumns_X_Y_Group.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.Group)]
    [InlineData("OneBookOneSheetThreeDoubleColumns_X_Y_Ignore.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.Ignore)]
    [InlineData("OneBookOneSheetThreeDoubleColumns_X_Y_Label.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.Label)]
    [InlineData("OneBookOneSheetThreeDoubleColumns_X_Y_Subject.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.Subject)]
    [InlineData("OneBookOneSheetThreeDoubleColumns_X_Y_Y.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.Y)]
    [InlineData("OneBookOneSheetThreeDoubleColumns_X_Y_YErr.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.YErr)]
    [InlineData("OneBookOneSheetThreeDoubleColumns_X_Y_Z.opju", SpreadColumnType.X, SpreadColumnType.Y, SpreadColumnType.Z)]
    [InlineData("OneBookOneSheetThreeDoubleColumns_Z_Y_Z.opju", SpreadColumnType.Z, SpreadColumnType.Y, SpreadColumnType.Z)]
    public void ExpectIndexOfXColumn(string shortFileName, SpreadColumnType expectedSpreadColumnType1, SpreadColumnType expectedSpreadColumnType2, SpreadColumnType expectedSpreadColumnType3)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "SpreadColumnType", shortFileName);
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

      Assert.NotNull(sheet.Columns); // with the expected number of columns
      Assert.Equal(3, sheet.Columns.Count);

      for (int i = 0; i < 3; i++)
      {
        var column = sheet.Columns[i];
        Assert.Equal("" + (char)('A' + i), column.Name); // the columns short names are expected to be A, B, C, D, E, F, G, H, I for the first 9 columns
        Assert.Equal(ValueType.Numeric, column.ValueType); // the expected column types are checked
        Assert.Equal(DeserializedDataType.Double, column.DeserializedDataType); // the expected column types are checked
        var expectedColumnType = i switch
        {
          0 => expectedSpreadColumnType1,
          1 => expectedSpreadColumnType2,
          2 => expectedSpreadColumnType3,
          _ => throw new InvalidOperationException("Unexpected column index")
        };
        Assert.Equal(expectedColumnType, column.ColumnType); // the expected column types are checked

        Assert.Equal(6.7, column.Width, 1E-6); // the columns width is expected to be 6.7 for all columns
        Assert.Empty(column.LongName);
        Assert.Empty(column.Unit);
        Assert.Empty(column.Comment);
      }
    }

    [Theory]
    [InlineData(0x81, 0x83)]
    [InlineData(0x82, 0x82)]
    public void UnprefixedColumnNameIsYWithEitherRowCountAndNameTag(byte countTag, byte nameTag)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "ColumnFormula", "OneBookOneSheetTwoColumns.opju");
      var data = File.ReadAllBytes(path);
      int offset = data.AsSpan().IndexOf(new byte[] { 0x81, 0x01, 0x07, 0x83, 0x01, 0x42, 0x88, 0x01, 0x09 });
      Assert.True(offset >= 0);
      data[offset] = countTag;
      data[offset + 3] = nameTag;

      using var stream = new MemoryStream(data);
      var columns = Assert.Single(Assert.Single(new OriginOpjuParser(stream).Books).Sheets).Columns;
      Assert.Equal("A", columns[0].Name);
      Assert.Equal(SpreadColumnType.X, columns[0].ColumnType);
      Assert.Equal("B", columns[1].Name);
      Assert.Equal(SpreadColumnType.Y, columns[1].ColumnType);
      Assert.Equal(7, columns[1].Data[0].AsDouble());
    }
  }
}
