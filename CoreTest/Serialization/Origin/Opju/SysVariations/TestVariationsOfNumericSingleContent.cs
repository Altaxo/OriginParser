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
  /// <summary>Tests decoding of single-precision worksheet values.</summary>
  public class TestVariationsOfNumericSingleContent
  {
    /// <summary>Checks decoded single-precision values across representative encodings.</summary>
    [Theory]
    [InlineData("OneBookOneSheetOneRealColumn.opju", new float[] { })]
    [InlineData("OneBookOneSheetOneRealColumnAlternatingValues.opju", new float[] { 1, 2, 1, 2 })]
    [InlineData("OneBookOneSheetOneRealColumnDifferentExponent.opju", new float[] { 1, 2 })]
    [InlineData("OneBookOneSheetOneRealColumnFourOne.opju", new float[] { 1, 1, 1, 1 })]
    [InlineData("OneBookOneSheetOneRealColumnOneBlankTwo.opju", new float[] { 1, 0, 2 })]
    [InlineData("OneBookOneSheetOneRealColumnOneOne.opju", new float[] { 1 })]
    [InlineData("OneBookOneSheetOneRealColumnOneOneBitDifference.opju", new float[] { 1, 1.0000001f })]
    [InlineData("OneBookOneSheetOneRealColumnSameExponent.opju", new float[] { 1, 1.5f })]
    [InlineData("OneBookOneSheetOneRealColumnSignChange.opju", new float[] { 1, -1 })]
    [InlineData("OneBookOneSheetOneRealColumnThreeOne.opju", new float[] { 1, 1, 1 })]
    [InlineData("OneBookOneSheetOneRealColumnTwoOne.opju", new float[] { 1, 1 })]
    [InlineData("OneBookOneSheetOneRealColumnTwoRepeatedRuns.opju", new float[] { 1, 1, 2, 2 })]
    [InlineData("OneBookOneSheetOneRealColumnTwoRepeatedRuns8.opju", new float[] { 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2 })]
    [InlineData("OneBookOneSheetOneRealColumnTwoRepeatedRuns16.opju", new float[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2 })]
    [InlineData("OneBookOneSheetOneRealColumnWith4Numbers.opju", new float[] { 2.137f, 3.983f, 1.111f, 7.787f })]
    [InlineData("OneBookOneSheetOneRealColumnWith4Numbers_3EqualNumbers.opju", new float[] { 2.137f, 2.137f, 2.137f, 7.787f })]
    [InlineData("OneBookOneSheetOneRealColumnWith4Numbers_AtRow10.opju", new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2.137f, 3.983f, 1.111f, 7.787f })]
    [InlineData("OneBookOneSheetOneRealColumnWith4Numbers_PlusRunOf17Ones.opju", new float[] { 2.137f, 3.983f, 1.111f, 7.787f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 })]
    [InlineData("OneBookOneSheetOneRealColumnWith4Numbers_With5EmptyRowsInbetween.opju", new float[] { 2.137f, 3.983f, 0, 0, 0, 0, 0, 1.111f, 7.787f })]
    [InlineData("OneBookOneSheetOneRealColumnWith7Numbers.opju", new float[] { 2.137f, 3.983f, 1.111f, 7.787f, 1.23E-14f, 7.465E29f, -84578.0f })]
    [InlineData("OneBookOneSheetOneRealColumnZeroTransition.opju", new float[] { 0, 1, 0 })]
    public void ExpectContent(string shortFileName, float[] expectedContent)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumericSingleContent", shortFileName);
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
      Assert.Equal(DeserializedDataType.Single, column.DeserializedDataType); // the expected column types are checked
      Assert.Equal(SpreadColumnType.X, column.ColumnType);
      Assert.Equal(6.7, column.Width, 1E-6); // the columns width is expected to be 6.7 for all columns
      Assert.Empty(column.LongName);
      Assert.Empty(column.Unit);
      Assert.Empty(column.Comment);

      Assert.NotNull(column.Data);
      Assert.True(column.Data.Count >= expectedContent.Length, $"Expected at least {expectedContent.Length} decoded rows, got {column.Data.Count}.");
      for (int row = 0; row < column.Data.Count; row++)
      {
        var actual = column.Data[row];
        if (row < expectedContent.Length)
        {
          Assert.True(actual.IsDouble, $"Row {row}: expected a numeric value.");
          Assert.Equal((double)expectedContent[row], actual.AsDouble(), 1e-7);
        }
        else
        {
          Assert.True(actual.IsEmpty || (actual.IsDouble && double.IsNaN(actual.AsDouble())),
              $"Row {row}: expected an empty cell.");
        }
      }
    }
  }
}
