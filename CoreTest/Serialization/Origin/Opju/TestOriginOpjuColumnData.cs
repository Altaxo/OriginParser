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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  /// <summary>Tests decoding of OPJU dataset value blocks and worksheet or matrix columns.</summary>
  public class TestOriginOpjuColumnData
  {
    /// <summary>Gets all OPJU fixtures as relative paths for the data-driven tests.</summary>
    public static IEnumerable<object[]> FixtureFiles => Directory.EnumerateFiles(FixtureDirectory, "*.opju", SearchOption.AllDirectories)
        .OrderBy(path => path, StringComparer.Ordinal)
        .Select(path => new object[] { Path.GetRelativePath(FixtureDirectory, path) });

    /// <summary>Checks dataset-section decoding for every fixture without requiring window metadata.</summary>
    [Theory]
    [MemberData(nameof(FixtureFiles))]
    public void DatasetSectionsDecodeWithoutWindowMetadata(string relativePath)
    {
      var parser = ParseDatasetSection(File.ReadAllBytes(Path.Combine(FixtureDirectory, relativePath)));
      var blocks = parser.Records.OfType<OriginOpjuParser.ValueBlockRecord>().ToArray();
      var columns = parser.Books.SelectMany(book => book.Sheets).SelectMany(sheet => sheet.Columns)
          .Concat(parser.Matrices.SelectMany(matrix => matrix.Datasets)).ToArray();

      Assert.Equal(blocks.Length, columns.Length);
      for (int i = 0; i < blocks.Length; ++i)
      {
        Assert.Equal((int)blocks[i].ItemCount, columns[i].NumRows);
        Assert.InRange(columns[i].Data.Count, 0, columns[i].NumRows);
      }
    }

    /// <summary>Checks extended text/numeric widths and worksheet descriptor flags from additional projects.</summary>
    [Theory]
    [InlineData(0x10, 0x10)]
    [InlineData(0x30, 0x11)]
    public void ExtendedTextNumericWidthAndWorksheetFlagsAreDecoded(byte flags, byte kind)
    {
      var original = ReadFixture("TwoWorksheets.opju");
      var data = original.ToList();
      Assert.Equal(new byte[] { 0x85, 0x02, 0x0A, 0x14, 0x96 }, data.Skip(0x104).Take(5));
      data[0xE6]++;
      data[0x105] = 3;
      data[0x107] = 0;
      data.Insert(0x108, flags);
      data[0x109] = 0x95;
      data[0x114] = 0xCB;
      data[0x115] = kind;

      var parser = ParseDatasetSection(data.ToArray());
      var block = parser.Records.OfType<OriginOpjuParser.ValueBlockRecord>().First();
      var column = Assert.Single(parser.Books, book => book.Name == "Book1").Sheets[0].Columns[0];
      Assert.Equal(OriginOpjuParser.ValueBlockItemType.TextNumeric, block.Item.ItemType);
      Assert.False(block.Item.IsUnsigned);
      Assert.Equal("Book1_A", column.DatasetName);
      Assert.Equal(ParseDatasetSection(original).Books[0].Sheets[0].Columns[0].Data.Select(value => value.AsDouble()),
          column.Data.Select(value => value.AsDouble()));
    }

    /// <summary>Verifies numeric matrix values are retained rather than treated as worksheet padding.</summary>
    [Fact]
    public void MatrixNumericValuesAreNotWorksheetPadding()
    {
      var parser = ParseDatasetSection(ReadFixture("Matrix2x3OfDifferentTypes.opju"));
      var numericTypes = new[] { DeserializedDataType.Byte, DeserializedDataType.SByte, DeserializedDataType.UInt16,
                DeserializedDataType.Int16, DeserializedDataType.UInt32, DeserializedDataType.Int32, DeserializedDataType.Single };
      var datasets = parser.Matrices.SelectMany(matrix => matrix.Datasets)
          .Where(column => numericTypes.Contains(column.DeserializedDataType)).ToArray();

      Assert.Equal(numericTypes.Length, datasets.Length);
      foreach (var column in datasets)
        Assert.Equal(new[] { 11.0, 12.0, 21.0, 22.0, 31.0, 32.0 }, column.Data.Select(value => value.AsDouble()));
    }



    /// <summary>Verifies the double literal run used by Zeit columns such as V12T31303050S_B.</summary>
    [Fact]
    public void DoubleLiteralRunDecodesPredictedValues()
    {
      byte[] data =
      [
        0x0A, 5, 30, 5, 0x0C, 0xE7,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xD8, 0x3F,
        0x33, 0x33, 0x33, 0x33, 0x33, 0x33, 0x01,
        0x0E, 0x24, 0x5F, 0xF2, 0x25, 0x5F, 0xF2,
        0x01, 0x08, 0x50, 0x17, 0x6C, 0xC1, 0x16, 0x6C, 0xC1,
        0xD8, 0x3F, 0x2E, 0x65
      ];
      var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(OriginOpjuParser.ValueBlockItemType.Double, 1, 0x52, 8, false);
      var block = new OriginOpjuParser.ValueBlockRecord { Offset = 0, Payload = data, Item = descriptor, ItemCount = 30 };
      var decode = typeof(OriginOpjuParser).GetMethod("DecodeValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, ReadOnlyMemory<byte>, List<Variant>>>();

      var values = decode(block, ReadOnlyMemory<byte>.Empty);

      Assert.Equal(0.375, values[0].AsDouble());
      Assert.Equal(0.39375, values[1].AsDouble());
      Assert.Equal(0.38680555555555557, values[2].AsDouble());
    }

    /// <summary>Verifies that a truncated complex literal is rejected.</summary>
    [Fact]
    public void TruncatedComplexLiteralIsRejected()
    {
      byte[] data = [0x0A, 5, 1, 1, 0x0C, 0x77, 0];
      Assert.Throws<InvalidDataException>(() => DecodeComplexBlock(data));
    }

    /// <summary>Verifies that a singleton complex run accepts compact real and imaginary components.</summary>
    [Fact]
    public void SingletonComplexRunCanUseCompactComponents()
    {
      byte[] data = [0x0A, 5, 1, 1, 0x1A, 0xF0, 0x3F, 0x1A, 0, 0x40];
      var (real, imaginary) = DecodeComplexBlock(data);
      Assert.Equal(1.0, Assert.Single(real).AsDouble());
      Assert.Equal(2.0, Assert.Single(imaginary));
    }

    /// <summary>Verifies that unconsumed bytes at the end of a complex block are rejected.</summary>
    [Fact]
    public void ComplexBlockRejectsTrailingBytes()
    {
      byte[] data = [0x0A, 5, 1, 2, 0x65, 0x64, 0];
      var error = Assert.Throws<InvalidDataException>(() => DecodeComplexBlock(data));
      Assert.Contains("trailing bytes", error.Message);
    }

    /// <summary>Decodes a complex value block through the parser's internal decoder.</summary>
    /// <param name="data">The encoded value-block bytes.</param>
    /// <returns>The decoded real and imaginary components.</returns>
    static (List<Variant>, List<double>) DecodeComplexBlock(byte[] data)
    {
      var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(OriginOpjuParser.ValueBlockItemType.Complex, 1, 0x52, 16, false);
      var block = new OriginOpjuParser.ValueBlockRecord { Offset = 0, Payload = data, Item = descriptor, ItemCount = 1 };
      var decode = typeof(OriginOpjuParser).GetMethod("DecodeComplexValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, (List<Variant>, List<double>)>>();
      return decode(block);
    }

    /// <summary>Verifies singleton text entries can alternate with numeric and referenced runs.</summary>
    [Fact]
    public void SingletonStringsCanAlternateWithNumbersAndReferenceRuns()
    {
      var parser = ParseDatasetSection(ReadFixture("TwoWorksheets.opju"));
      var book = Assert.Single(parser.Books, book => book.Name == "Book2");
      var columns = Assert.Single(book.Sheets).Columns;

      Assert.Equal(new[] { "1,1", "2,2", "3,3" }, columns[0].Data.Select(value => value.AsString()));
      Assert.Equal(3, columns[1].Data.Count);
      Assert.Equal("4,4", columns[1].Data[0].AsString());
      Assert.Equal(5.5, columns[1].Data[1].AsDouble());
      Assert.Equal("6,6", columns[1].Data[2].AsString());
    }

    /// <summary>Standalone blank markers do not consume the next numeric or string row.</summary>
    [Fact]
    public void StandaloneTextNumericBlankIsDecodedAsOneEmptyCell()
    {
      byte[] data = [0x0A, 5, 5, 0, 0, 0x65, 0, 0, 0x1A, 0xF0, 0x3F, 1, 0, 0, 0, 0, 0x65, 0, 0, 0x1A, 0, 0x40, 0xCE, 0xFA];
      var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(OriginOpjuParser.ValueBlockItemType.TextNumeric, 0x21, 0x61, 10, false);
      var walk = typeof(OriginOpjuParser).GetMethod("WalkValueBlockItems", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<byte[], int, uint, OriginOpjuParser.ValueBlockItemDescriptor, int, bool, int>>();
      Assert.Equal(data.Length, walk(data, 3, 5, descriptor, 0, true));
      var values = DecodeTextNumericBlock(data, 5);
      Assert.Equal(5, values.Count);
      Assert.True(values[0].IsEmpty);
      Assert.Equal(1.0, values[1].AsDouble());
      Assert.True(values[2].IsEmpty);
      Assert.True(values[3].IsEmpty);
      Assert.Equal(2.0, values[4].AsDouble());
    }

    /// <summary>
    /// A text/numeric column without a string pool behind its value block writes the strings into the block itself:
    /// a length byte below 0x80 followed by the UTF-8 bytes, the length 0 being the blank. The rows here are the cell
    /// references of such a column.
    /// </summary>
    [Fact]
    public void TextNumericWithoutStringPoolDecodesInlineStrings()
    {
      byte[] data =
      [
        0x0A, 5, 6,
        0xFF, 0xFF, 3, 1, 0x05,                   // three different strings
          2, (byte)'a', (byte)'b', 0, 1, (byte)'x',
        0xFF, 0xFF, 2, 1, 4,                      // two equal strings
          3, (byte)'A', (byte)'B', (byte)'C',
        0x01, 0x00, 2, (byte)'c', (byte)'d',      // a standalone string row
        0xCE, 0xFA
      ];
      var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(OriginOpjuParser.ValueBlockItemType.TextNumeric, 0x21, 0x61, 10, false);
      var walk = typeof(OriginOpjuParser).GetMethod("WalkValueBlockItems", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<byte[], int, uint, OriginOpjuParser.ValueBlockItemDescriptor, int, bool, int>>();
      Assert.Equal(data.Length, walk(data, 3, 6, descriptor, 0, false));

      var block = new OriginOpjuParser.ValueBlockRecord { Offset = 0, Payload = data, Item = descriptor, ItemCount = 6, HasStringPool = false };
      var decode = typeof(OriginOpjuParser).GetMethod("DecodeValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, ReadOnlyMemory<byte>, List<Variant>>>();
      var values = decode(block, ReadOnlyMemory<byte>.Empty);

      Assert.Equal(new[] { "ab", string.Empty, "x", "ABC", "ABC", "cd" },
          values.Select(value => value.IsEmpty ? string.Empty : value.AsString()));
    }

    /// <summary>Verifies that string-reference runs can contain blank values.</summary>
    [Fact]
    public void StringReferenceRunsCanIncludeBlanks()
    {
      var parser = ParseDatasetSection(ReadFixture("WksThreeGroups.opju"));
      var book = Assert.Single(parser.Books, book => book.Name == "Text");
      var columns = Assert.Single(book.Sheets).Columns;

      foreach (var column in columns.Where(column => column.DeserializedDataType == DeserializedDataType.TextAndNumber))
      {
        Assert.Equal(new[] { "Hallo", "Ola" }, column.Data.Select(value => value.AsString()));
      }
      Assert.Equal(5, columns.Count(column => column.DeserializedDataType == DeserializedDataType.TextAndNumber));
    }

    /// <summary>Verifies decoding when a string pool contains only one string.</summary>
    [Fact]
    public void APoolCanContainOnlyOneString()
    {
      var parser = ParseDatasetSection(ReadFixture("WksDifferentNumericColumns.opju"));
      var column = Assert.Single(Assert.Single(parser.Books).Sheets).Columns[0];

      Assert.Equal(2, column.Data.Count);
      Assert.Equal("Text", column.Data[0].AsString());
      Assert.Equal(1.5, column.Data[1].AsDouble());
    }

    /// <summary>Verifies oversized and malformed variable-length references are rejected.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void TextNumericRejectsInvalidVariableLengthReferences(bool run, bool oversized)
    {
      byte[] reference = oversized ? [0x80, 0x80, 0x80, 0x80, 0x08] : [0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
      byte[] prefix = run ? [0x0A, 4, 1, 0xFF, 0xFF, 1, 1, 2] : [0x0A, 4, 1, 1, 0];
      var data = prefix.Concat(reference).Concat(new byte[] { 0xCE, 0xFA }).ToArray();
      var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(OriginOpjuParser.ValueBlockItemType.TextNumeric, 0x21, 0x61, 10, false);
      var walk = typeof(OriginOpjuParser).GetMethod("WalkValueBlockItems", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<byte[], int, uint, OriginOpjuParser.ValueBlockItemDescriptor, int, bool, int>>();
      var decode = typeof(OriginOpjuParser).GetMethod("DecodeValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, ReadOnlyMemory<byte>, List<Variant>>>();
      var block = new OriginOpjuParser.ValueBlockRecord { Offset = 0, Payload = data, Item = descriptor, ItemCount = 1 };
      var pool = ReadFixture("TwoWorksheets.opju").AsMemory(0x2D3, 0x3F);
      if (oversized)
      {
        Assert.Equal(data.Length, walk(data, 3, 1, descriptor, 0, true));
        Assert.Contains("invalid string offset", Assert.Throws<InvalidDataException>(() => decode(block, pool)).Message);
      }
      else
      {
        Assert.Contains("variable-length integer", Assert.Throws<InvalidDataException>(() => walk(data, 3, 1, descriptor, 0, true)).Message);
        Assert.Contains("variable-length integer", Assert.Throws<InvalidDataException>(() => decode(block, pool)).Message);
      }
    }

    /// <summary>Verifies invalid variable-length pool properties are rejected.</summary>
    [Theory]
    [InlineData(0, 0x25)]
    [InlineData(1, 0x01)]
    [InlineData(2, 0xFF)]
    public void InvalidStringPoolPropertyLengthIsRejected(int mutation, byte replacement)
    {
      var data = ReadFixture("TwoWorksheets.opju");
      var (record, _) = OriginOpjuParser.VariableLengthPrefixedRecord.Read(data, 0x2D2);
      var pool = record.Payload.Slice(record.NumberOfLengthBytes, record.Payload.Length - record.NumberOfLengthBytes - 1).ToArray();
      if (mutation == 2)
        Array.Fill(pool, replacement, 22, 5);
      else
        pool[22 + mutation] = replacement;

      var error = Assert.Throws<InvalidDataException>(() => DecodeStringPool(pool));
      Assert.Contains("invalid property length or terminator", error.Message);
    }

    static Dictionary<int, string> DecodeStringPool(ReadOnlyMemory<byte> pool)
    {
      var decode = typeof(OriginOpjuParser).GetMethod("ReadStringPool", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<ReadOnlyMemory<byte>, int, Dictionary<int, string>>>();
      return decode(pool, 0);
    }

    /// <summary>Verifies invalid string references and compressed pools are rejected with diagnostics.</summary>
    [Theory]
    [InlineData(0x2C0, 2, "invalid string offset")]
    [InlineData(0x2CA, 0, "run control")]
    [InlineData(0x2EB, 0x23, "LZ4")]
    [InlineData(0x2EE, 0xFF, "decompressed length")]
    [InlineData(0x302, 0, "LZ4 match")]
    [InlineData(0x305, 0xFF, "UTF-8")]
    [InlineData(0x311, 1, "terminator")]
    public void InvalidReferencesAndCompressedPoolsAreRejected(int offset, byte replacement, string diagnostic)
    {
      var data = ReadFixture("TwoWorksheets.opju");
      data[offset] = replacement;

      var error = Assert.Throws<InvalidDataException>(() => ParseDatasetSection(data));
      Assert.Contains(diagnostic, error.Message);
    }

    /// <summary>Verifies integer zero runs can extend across the populated-row boundary.</summary>
    [Theory]
    [InlineData(OriginOpjuParser.ValueBlockItemType.Byte, 1)]
    [InlineData(OriginOpjuParser.ValueBlockItemType.SByte, 1)]
    [InlineData(OriginOpjuParser.ValueBlockItemType.UInt16, 2)]
    [InlineData(OriginOpjuParser.ValueBlockItemType.Int16, 2)]
    [InlineData(OriginOpjuParser.ValueBlockItemType.UInt32, 4)]
    [InlineData(OriginOpjuParser.ValueBlockItemType.Int32, 4)]
    public void IntegerZeroRunCanCrossPopulatedExtent(OriginOpjuParser.ValueBlockItemType type, int width)
    {
      var data = width == 2 ? new byte[] { 0x0A, 5, 4, 8, 0, 0 } : new byte[] { 0x0A, 5, 4, 8, 0 };
      var values = DecodeIntegerBlock(data, type, width, 2);

      Assert.Equal(4, values.Count);
      Assert.Equal(0, values[0].AsDouble());
      Assert.Equal(0, values[1].AsDouble());
      Assert.True(double.IsNaN(values[2].AsDouble()));
      Assert.True(double.IsNaN(values[3].AsDouble()));
    }

    /// <summary>Verifies nonzero integer padding is rejected when the populated extent is known.</summary>
    [Fact]
    public void IntegerPaddingMustBeZeroWhenExtentIsKnown()
    {
      byte[] data = [0x0A, 5, 4, 8, 1];
      var error = Assert.Throws<InvalidDataException>(() => DecodeIntegerBlock(data, OriginOpjuParser.ValueBlockItemType.Byte, 1, 2));
      Assert.Contains("row 2", error.Message);
    }

    /// <summary>Verifies integer values remain data when no populated extent is declared.</summary>
    [Fact]
    public void IntegerValuesArePreservedWhenExtentIsUnknown()
    {
      byte[] data = [0x0A, 5, 4, 8, 1];
      var values = DecodeIntegerBlock(data, OriginOpjuParser.ValueBlockItemType.Byte, 1, -1);
      Assert.Equal(new[] { 1.0, 1.0, 1.0, 1.0 }, values.Select(value => value.AsDouble()));
    }

    /// <summary>Decodes an integer value block using the parser's internal decoder.</summary>
    /// <param name="data">The encoded value-block bytes.</param>
    /// <param name="type">The integer item type.</param>
    /// <param name="width">The width of each item in bytes.</param>
    /// <param name="populatedExtent">The announced populated extent, or -1 when unknown.</param>
    /// <returns>The decoded values.</returns>
    static List<Variant> DecodeIntegerBlock(byte[] data, OriginOpjuParser.ValueBlockItemType type, int width, int populatedExtent)
    {
      var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(type, 0, 0, width, false) { PopulatedExtent = populatedExtent };
      var block = new OriginOpjuParser.ValueBlockRecord { Offset = 0, Payload = data, Item = descriptor, ItemCount = 4 };
      var decode = typeof(OriginOpjuParser).GetMethod("DecodeValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, ReadOnlyMemory<byte>, List<Variant>>>();
      return decode(block, ReadOnlyMemory<byte>.Empty);
    }

    /// <summary>Decodes a text-numeric block using a string pool from a project fixture.</summary>
    /// <param name="data">The encoded value-block bytes.</param>
    /// <param name="rows">The number of rows in the block.</param>
    /// <param name="stringPool">An optional string pool; defaults to a small fixture pool.</param>
    /// <returns>The decoded values.</returns>
    static List<Variant> DecodeTextNumericBlock(byte[] data, uint rows, ReadOnlyMemory<byte>? stringPool = null)
    {
      var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(
          OriginOpjuParser.ValueBlockItemType.TextNumeric, 0x21, 0x61, 10, false);
      var walk = typeof(OriginOpjuParser).GetMethod("WalkValueBlockItems", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<byte[], int, uint, OriginOpjuParser.ValueBlockItemDescriptor, int, bool, int>>();
      Assert.Equal(data.Length, walk(data, 3, rows, descriptor, 0, true));

      var block = new OriginOpjuParser.ValueBlockRecord { Offset = 0, Payload = data, Item = descriptor, ItemCount = rows };
      var decode = typeof(OriginOpjuParser).GetMethod("DecodeValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, ReadOnlyMemory<byte>, List<Variant>>>();
      var pool = stringPool ?? ReadFixture("TwoWorksheets.opju").AsMemory(0x2D3, 0x3F);
      return decode(block, pool);
    }

    /// <summary>Parses the dataset section without invoking the window metadata reader.</summary>
    /// <param name="data">The complete project bytes.</param>
    /// <returns>The parser containing the decoded dataset section.</returns>
    static OriginOpjuParser ParseDatasetSection(byte[] data)
    {
      Assert.Equal(new byte[] { 0, 0, 0, 0, 0x0A }, data[0xE0..0xE5]);
      var parser = new OriginOpjuParser();
      var read = typeof(OriginOpjuParser).GetMethod("ReadDataColumnSection", BindingFlags.Instance | BindingFlags.NonPublic)!
          .CreateDelegate<Action<byte[], int>>(parser);
      read(data, 0xE5);
      return parser;
    }

    /// <summary>Reads a fixture file from the shared OPJU test directory.</summary>
    /// <param name="name">The fixture file name relative to the fixture directory.</param>
    /// <returns>The fixture bytes.</returns>
    static byte[] ReadFixture(string name) => File.ReadAllBytes(Path.Combine(FixtureDirectory, name));

    /// <summary>Gets the root directory containing the OPJU test fixtures.</summary>
    static string FixtureDirectory => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683");
  }
}
