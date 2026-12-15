using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  /// <summary>Portable framing regressions reduced from external worksheet projects.</summary>
  public class WorksheetCorpusFramingTests
  {
    delegate (int Offset, int NextOffset, string Name) ReadSheet(byte[] data, int offset, int end,
        OriginOpjuParser.WindowRecord window, ReadOnlySpan<byte> subHeader, byte identifierTag,
        out int sheetNumber, out int columnCount);

    delegate OriginOpjuParser.ColumnDesignation ReadDesignation(byte[] data, ref int position, int end,
        OriginOpjuParser.WindowRecord window, int ordinal);

    delegate (int NextOffset, string LongName, string Unit, string Comment) ReadLongName(byte[] data,
        int offset, int end, OriginOpjuParser.WindowRecord window, int ordinal, out OriginOpjuParser.VariableLengthPrefixedRecord[] records);

    static OriginOpjuParser.WindowRecord Window => new()
    {
      Name = "Book1", Offset = 0, Payload = ReadOnlyMemory<byte>.Empty, Tag = 0x80, DeclaredLength = 1,
      LengthBytes = ReadOnlyMemory<byte>.Empty, SubHeader = ReadOnlyMemory<byte>.Empty, ContentEnd = 0, Children = []
    };

    static T Bind<T>(string name, OriginOpjuParser? parser = null) where T : Delegate
    {
      var method = typeof(OriginOpjuParser).GetMethod(name,
          BindingFlags.NonPublic | (parser is null ? BindingFlags.Static : BindingFlags.Instance))!;
      return parser is null ? method.CreateDelegate<T>() : method.CreateDelegate<T>(parser);
    }

    [Theory]
    [InlineData("\u0001\u0009_SEPD")]
    [InlineData("\u0001\u0023XFTHEME_SPARKLINES")]
    public void SheetNameBeforeSupplementalBlockRetainsExactBoundaryAndRawBytes(string marker)
    {
      var parser = new OriginOpjuParser();
      // The description of a sheet holds the eight byte identifier of the sheet, and the number of columns of the
      // sheet stands in the one byte record directly behind it.
      byte[] parent = [0x80, 0x15, 0x03, 0x00, 0x00, 0x5e, 0x84, 0x01, 0x07,
          0x88, 0x08, 0x7b, 0x14, 0xae, 0x47, 0xe1, 0x7a, 0xb4, 0x3f, 0x89, 0x01, 0x00];
      var name = Encoding.UTF8.GetBytes("Spitzenwerte");
      var payload = Encoding.UTF8.GetBytes(marker);
      byte[] data = [.. parent, 0xa6, (byte)name.Length, .. name, 0x0a, 0x00,
          (byte)payload.Length, .. payload, 0x0a, 0x80];
      var nameEnd = parent.Length + 2 + name.Length + 2;
      var sheet = Bind<ReadSheet>("ReadSheetDescription", parser)(data, 0, data.Length, Window,
          [0x03, 0x00, 0x00, 0x5e], 0x88, out var number, out var count);

      Assert.Equal("Spitzenwerte", sheet.Name);
      Assert.Equal(1, number);
      Assert.Equal(0, count);
      Assert.Equal(nameEnd, sheet.NextOffset);
      var readBlock = Bind<Func<byte[], int, int, int>>("ReadSheetSupplementalBlock", parser);
      Assert.Equal(data.Length - 1, readBlock(data, sheet.NextOffset, data.Length));
      var record = Assert.Single(parser.Records.OfType<OriginOpjuParser.VariableLengthPrefixedRecord>());
      Assert.Equal(data.AsSpan(nameEnd, data.Length - nameEnd - 1).ToArray(), record.Payload.ToArray());
    }

    [Fact]
    public void SupplementalBlockWithoutClosingLineFeedIsRejected()
    {
      byte[] data = [0x07, 0x01, 0x09, 0x5f, 0x53, 0x45, 0x50, 0x44, 0x00];
      var read = Bind<Func<byte[], int, int, int>>("ReadSheetSupplementalBlock", new OriginOpjuParser());
      Assert.Throws<InvalidDataException>(() => read(data, 0, data.Length));
    }

    [Theory]
    [InlineData(false, 0x01)]
    [InlineData(true, 0x01)]
    [InlineData(true, 0x08)]
    public void ExtendedDesignationRetainsOrdinalFlagRowCountAndRole(bool compact, byte unresolved)
    {
      byte[] header = compact
          ? [0x01, 0x10, 0x80, 0x04, 0x61, 0x00, 0x0b, unresolved]
          : [0x08, 0x10, 0x01, 0x00, 0x00, 0x61, 0x00, 0x0b, unresolved];
      byte[] content = [.. header, 0x80, 0x01, 0x0a, 0x83, 0x01, 0x47,
          0x88, 0x01, 0x09, 0x8d, 0x01, 0x43, 0xbf, 0xbf, 0xbf, 0xbf, 0xbf, 0xbf];
      byte[] data = [0x80, (byte)(content.Length + 1), .. content, 0xa2, 0x00, 0x02, 0x01, 0x00, 0x0a, 0x00];
      int position = 0;
      var column = Bind<ReadDesignation>("ReadColumnDesignation", new OriginOpjuParser())(
          data, ref position, data.Length, Window, 7);

      Assert.Equal(data.Length, position);
      Assert.Equal(position, column.NextOffset);
      Assert.Equal(0x61, column.Ordinal);
      Assert.Equal(0x0b, column.Flag);
      Assert.Equal("G", column.Name);
      Assert.Equal(10, column.RowCount);
      Assert.Equal(SpreadColumnType.Y, column.ColumnType);
      Assert.Equal(ValueType.TextNumeric, column.ValueType);
      Assert.Equal(67, column.Widthx10);
      Assert.Equal(string.Empty, column.LongName);
    }

    [Theory]
    [InlineData(0xa0)]
    [InlineData(0xa2)]
    public void MetadataFreeEmptyTextHasItsOwnTerminator(byte tag)
    {
      byte[] data = [tag, 0x00, 0x02, 0x01, 0x00, 0x0a, 0x00];
      var result = Bind<ReadLongName>("ReadColumnLongName")(data, 0, data.Length, Window, 1, out _);
      Assert.Equal((data.Length, string.Empty, string.Empty, string.Empty), result);
    }

    [Theory]
    [InlineData("8101000A0B0A50726F6265204E722E000A00", 3, 13, 1, "Probe Nr.")]
    [InlineData("81000D0C56657273756368204E722E000A00", 1, 15, 1, "Versuch Nr.")]
    [InlineData("9A0004032D2D000A00", 1, 6, 1, "--")]
    [InlineData("9A00000207080A", 1, 1, 4, "")]
    public void ColumnSuffixFramesThreeRecordsWithoutConsumingTheFollowingRecord(string hex, int first, int second, int third, string name)
    {
      var suffix = Convert.FromHexString(hex);
      byte[] data = [.. suffix, 0x80, 0x02, 0x01];
      var read = Bind<ReadLongName>("ReadColumnLongName");
      var result = read(data, 0, data.Length, Window, 1, out var records);
      Assert.Equal((suffix.Length, name, string.Empty, string.Empty), result);
      Assert.Equal(new[] { 1, 1 + first, 1 + first + second }, records.Select(r => r.Offset));
      Assert.Equal(new[] { first, second, third }, records.Select(r => r.Payload.Length));
      Assert.Equal(suffix[1..], records.SelectMany(r => r.Payload.ToArray()));
      Assert.Throws<InvalidDataException>(() => read(data, 0, suffix.Length - 1, Window, 1, out _));
    }

    [Fact]
    public void Flag01DesignationsReorderColumnsWithoutMovingValuesToAnotherDataset()
    {
      string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683",
          "SysVariations", "ColumnFormula", "OneBookOneSheetTwoColumns_FormulaInA.opju");
      using var stream = File.OpenRead(path);
      var parser = new OriginOpjuParser(stream);
      var book = Assert.Single(parser.Books);
      var original = Assert.Single(book.Sheets).Columns.ToArray();
      var apply = Bind<Func<OriginOpjuParser.WindowRecord, int, IReadOnlyList<OriginOpjuParser.ColumnDesignation>, IReadOnlyList<OriginOpjuParser.SpreadColumn>>>(
          "ApplyColumnDesignations", parser);
      OriginOpjuParser.ColumnDesignation Designation(string name, byte ordinal) =>
          new(0, ordinal, 0x01, name, SpreadColumnType.Y, ValueType.Numeric, null, 0, 0, name + " long name", "", "");
      var columns = apply(Window, 1, [Designation("B", 2), Designation("A", 1)]);

      Assert.Equal(new[] { "Book1_B", "Book1_A" }, columns.Select(c => c.DatasetName));
      Assert.Equal(new[] { "B long name", "A long name" }, columns.Select(c => c.LongName));
      Assert.Equal(new[] { 0, 1 }, columns.Select(c => c.Index));
      Assert.Same(original[1], columns[0]);
      Assert.Same(original[0], columns[1]);
      Assert.Same(columns, Assert.Single(book.Sheets).Columns);
    }

    [Fact]
    public void LegacyDatasetNameKeepsSharpSButMatchesTheStoredShortName()
    {
      string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "OneWorksheet.opju");
      var data = File.ReadAllBytes(path);
      var parser = new OriginOpjuParser();
      var record = parser.ParseIntoRecords(data).OfType<OriginOpjuParser.ParentRecord>()
          .SelectMany(p => p.Children).OfType<OriginOpjuParser.TLVRecord>().First(r => r.Text == "Book1_A");
      // Insert the legacy byte inside the counted dataset name and update both enclosing lengths.
      var parent = parser.Records.OfType<OriginOpjuParser.ParentRecord>().First(p => p.Children.Contains(record));
      Assert.InRange(data[parent.Offset + 1], 4, 126);
      int end = record.NextOffset;
      byte[] modified = [.. data[..end], 0xDF, .. data[end..]];
      ++modified[parent.Offset + 1];
      ++modified[record.Offset + 1];
      var pointer = Assert.Single(parser.Records.OfType<OriginOpjuParser.ImageTableOffsetRecord>());
      var table = Assert.Single(parser.Records.OfType<OriginOpjuParser.ImageTableRecord>());
      var preview = Assert.Single(parser.Records.OfType<OriginOpjuParser.PngRecord>());
      System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(modified.AsSpan(pointer.Offset, 8), table.Offset + 1);
      System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(modified.AsSpan(table.Offset + 1 + 16, 8), preview.Offset + 1);

      parser = new OriginOpjuParser();
      parser.ParseIntoRecords(modified);
      var columns = Assert.Single(Assert.Single(parser.Books).Sheets).Columns;
      var legacy = Assert.Single(columns.Where(c => c.DatasetName == "Book1_A\u00df"));
      Assert.Equal("A", legacy.Name);
      // Apply the alternate layout starting from the dataset name, as before worksheet designations are applied.
      legacy.Name = "A\u00df";
      var apply = Bind<Func<OriginOpjuParser.WindowRecord, int, IReadOnlyList<OriginOpjuParser.ColumnDesignation>, IReadOnlyList<OriginOpjuParser.SpreadColumn>>>(
          "ApplyColumnDesignations", parser);
      var reordered = apply(Window, 1, columns.Reverse().Select(c => new OriginOpjuParser.ColumnDesignation(
          0, (byte)c.ColIndex, 0x01, c == legacy ? "A" : c.Name, SpreadColumnType.Y, ValueType.Numeric, null, 0, 0, "", "", "")).ToArray());
      Assert.Same(legacy, reordered[^1]);
      Assert.Equal("A", legacy.Name);
      Assert.Equal("Book1_A\u00df", legacy.DatasetName);
    }

    [Fact]
    public void SheetLocalSeparatorsDoNotConsumeThePreview()
    {
      byte[] run = [0, 0, 0, 0, 0, 0x0a];
      byte[] tail = [.. run, .. run, .. run, .. run, .. run, 0, .. run];
      byte[] data = [.. tail, 0x89, 0x50, 0x4e, 0x47];
      var skip = Bind<Func<byte[], int, int, OriginOpjuParser.WindowRecord, int, int>>("SkipSheetSeparatorRuns", new OriginOpjuParser());
      Assert.Equal(-1, skip(data, 0, tail.Length, Window, 1));
      Assert.Throws<InvalidDataException>(() => skip(data, 0, tail.Length - 1, Window, 1));
    }

    [Fact]
    public void MultibyteMetadataLengthDoesNotConsumeLongNameUnitOrComment()
    {
      var metadata = Enumerable.Repeat((byte)0x42, 213).ToArray();
      var text = Encoding.UTF8.GetBytes("Long name\r\nN\r\nComment\0");
      byte[] data = [0x9a, 0xd5, 0x01, .. metadata, 0x0a,
          (byte)(text.Length + 1), (byte)text.Length, .. text, 0x0a, 0x00];
      var result = Bind<ReadLongName>("ReadColumnLongName")(data, 0, data.Length, Window, 1, out _);
      Assert.Equal((data.Length, "Long name", "N", "Comment"), result);
    }

    const string AlternatePageTrailer = "81FC042B14000100920300010400E816EF060F009F12026F39AB030032000100092F07000100FFFF2750";
    const string StandardPageTrailer = "FFAB1102F7010F01000742FFFFFFFF0A002101FF01002F010001003950";

    /// <summary>The page trailer that remains once the TLV run in front of it is framed; the six bytes that the
    /// standard constant begins with are part of the payload of the last TLV record of that run.</summary>
    const string ShortPageTrailer = "0F01000742FFFFFFFF0A002101FF01002F010001003950";

    delegate bool ReadCompressedPage(byte[] data, int start, int end, out OriginOpjuParser.ParentRecord? parent,
        out OriginOpjuParser.WorksheetLayoutSettingsRecord? record);

    [Fact]
    public void CompressedWorksheetPageStepsToDesignationUsingDeclaredBoundaries()
    {
      byte[] firstParent = [0x80, 0x0b, 0x83, 0x05, .. "_LGS2"u8, 0x81, 0x01, 0x10];
      byte[] literal = [.. Convert.FromHexString(StandardPageTrailer), .. new byte[100]];
      // One final LZ4 literal run with a fake page trailer in its bytes.
      byte[] compressed = [0xf0, (byte)(literal.Length - 15), .. literal];
      byte[] block = [0xa9, 0, 0x80, 0x12, .. new byte[18], 0x81,
          (byte)(literal.Length | 0x80), 1, (byte)(compressed.Length | 0x80), 1, .. compressed, 0, 0, 0];
      byte[] secondParent = Convert.FromHexString("80460B000023D10063FF3501C7FF85C26604E6D43FEFC2EE13D4BF48007C020011013E003E00C2FFC2FF00018F075F5F57494F544E9B0101820A08010000FFFF0000FFFF8B01FF");
      byte[] settings = Convert.FromHexString("920080120703B808DA0A7C028C08B8080000DA0A0000");
      byte[] trailer = Convert.FromHexString(AlternatePageTrailer);
      byte[] data = [.. firstParent, .. block, .. secondParent, .. settings, .. trailer, .. new byte[13], 0x0a, 0x80];

      var read = Bind<ReadCompressedPage>("TryReadCompressedWorksheetPage");
      Assert.True(read(data, 0, data.Length, out var parent, out var record));
      Assert.NotNull(parent);
      Assert.NotNull(record);
      Assert.Equal(firstParent.Length, parent.NextOffset);
      Assert.Equal(parent.NextOffset, record.Offset);
      Assert.Equal((uint)literal.Length, record.UncompressedLength);
      Assert.Equal(compressed, record.CompressedData.ToArray());
      Assert.Equal(firstParent.Length + block.Length, record.NextOffset);
      using var writer = new StringWriter();
      record.Dump(writer);
      var header = Assert.Single(writer.ToString().Split('\n').Where(line => line.TrimStart().StartsWith($"{record.Offset:X8}: ", StringComparison.Ordinal)));
      Assert.StartsWith($"{record.Offset:X8}: WORKSHEETLAYOUTSETTINGS CompressedLength={compressed.Length:X} UncompressedLength={literal.Length:X} NextOffset={record.NextOffset:X8} A9 00 80 12", header);

      var parser = new OriginOpjuParser();
      var readEnd = Bind<Func<byte[], int, int, OriginOpjuParser.WindowRecord, bool, (int, int)>>("ReadWorksheetPageEnd", parser);
      int settingsOffset = record.NextOffset + secondParent.Length;
      int trailerOffset = settingsOffset + settings.Length;
      int separatorOffset = trailerOffset + trailer.Length;
      Assert.Equal((trailerOffset, data.Length - 1), readEnd(data, record.NextOffset, data.Length, Window, true));
      Assert.Equal(new[] { record.NextOffset, settingsOffset, settingsOffset + 2, trailerOffset, separatorOffset }, parser.Records.Select(r => r.Offset));
      Assert.Equal(new[] { settingsOffset, settingsOffset + 2, trailerOffset, separatorOffset, data.Length - 1 }, parser.Records.Select(r => r.NextOffset));
      var continuation = Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[0]);
      Assert.Equal(secondParent[2..], continuation.Payload.ToArray());
      Assert.Contains(continuation.Children.OfType<OriginOpjuParser.TLVRecord>(), child => child.Tag == 0x8f && child.Text == "__WIOTN");
      var emptyTlv = Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[1]);
      Assert.Equal(0x92, emptyTlv.Tag);
      Assert.Empty(emptyTlv.Payload.ToArray());
      var settingsTlv = Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[2]);
      Assert.Equal(0x80, settingsTlv.Tag);
      Assert.Equal(settings[4..], settingsTlv.Payload.ToArray());
      var pageTrailer = Assert.IsType<OriginOpjuParser.PageTrailer>(parser.Records[3]);
      Assert.Equal(trailer, pageTrailer.Payload.ToArray());
      writer.GetStringBuilder().Clear();
      pageTrailer.Dump(writer);
      Assert.StartsWith($"{trailerOffset:X8}: PageTrailer ", writer.ToString());
      Assert.IsType<OriginOpjuParser.Separator000ARecord>(parser.Records[4]);
      Assert.Throws<InvalidDataException>(() => read(data, 0, record.NextOffset - 1, out _, out _));
      data[record.NextOffset - 1] = 1;
      Assert.Throws<InvalidDataException>(() => read(data, 0, data.Length, out _, out _));
    }

    [Theory]
    [InlineData(AlternatePageTrailer)]
    [InlineData(StandardPageTrailer)]
    public void PageTrailerEndsExactlyBeforeThirteenZerosAndLineFeed(string hex)
    {
      var trailer = Convert.FromHexString(hex);
      byte[] data = [0x12, 0x34, .. trailer, .. new byte[13], 0x0a, 0x80];
      var parser = new OriginOpjuParser();
      var read = Bind<Func<byte[], int, int, OriginOpjuParser.WindowRecord, bool, (int, int)>>("ReadWorksheetPageEnd", parser);
      Assert.Equal((2, data.Length - 1), read(data, 0, data.Length, Window, false));
      var record = Assert.IsType<OriginOpjuParser.PageTrailer>(parser.Records[0]);
      Assert.Equal(trailer, record.Payload.ToArray());
      Assert.Equal(2 + trailer.Length, record.NextOffset);
    }

    /// <summary>
    /// The page trailer of a worksheet page is variable in length and content, so only the 0x50 byte in front of the
    /// thirteen zero bytes and the line feed is retained when none of the known trailer constants matches.
    /// </summary>
    [Fact]
    public void UnknownPageTrailerIsAnchoredAtTheByteBeforeTheSeparator()
    {
      byte[] data = [0x81, 0xfc, 0x04, 0x98, 0x12, 0x2a, 0x7b, 0x02, 0x04, 0x00, 0x2f, 0x07, 0x00, 0x01, 0x00, 0xff, 0xff, 0x27, 0x50,
          .. new byte[13], 0x0a, 0x80, 0x2e];
      var parser = new OriginOpjuParser();
      var read = Bind<Func<byte[], int, int, OriginOpjuParser.WindowRecord, bool, (int, int)>>("ReadWorksheetPageEnd", parser);
      Assert.Equal((18, data.Length - 2), read(data, 0, data.Length, Window, false));
      var trailer = Assert.IsType<OriginOpjuParser.PageTrailer>(parser.Records[0]);
      Assert.Equal(new byte[] { 0x50 }, trailer.Payload.ToArray());
      var separator = Assert.IsType<OriginOpjuParser.Separator000ARecord>(parser.Records[1]);
      Assert.Equal(19, separator.Offset);
      Assert.Equal(data.Length - 2, separator.NextOffset);
    }

    /// <summary>A page section that holds only a compressed worksheet page is closed by five zero bytes and a line feed.</summary>
    [Fact]
    public void CompressedWorksheetPageIsClosedByShortSeparator()
    {
      byte[] data = [.. new byte[5], 0x0a, 0x80, 0x2e, 0x01];
      var parser = new OriginOpjuParser();
      var read = Bind<Func<byte[], int, int, OriginOpjuParser.WindowRecord, bool, (int, int)>>("ReadWorksheetPageEnd", parser);
      Assert.Equal((0, 6), read(data, 0, data.Length, Window, true));
      var separator = Assert.Single(parser.Records);
      Assert.IsType<OriginOpjuParser.Separator000ARecord>(separator);
      Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0x0a }, separator.Payload.ToArray());
    }

    /// <summary>
    /// Behind a compressed worksheet page the bytes in front of the page trailer are a run of ordinary TLV records. The
    /// run is anchored by the <c>92 00 80 12</c> pair and ends where its framing breaks, so only the bytes behind the
    /// last framed record are the page trailer.
    /// </summary>
    [Fact]
    public void CompressedPageEndIsFramedAsTLVRunUpToThePageTrailer()
    {
      // Bytes that are framed by parent records rather than by the run, so the walk does not begin at the page tail.
      byte[] unframed = [0x80, 0x04, 0x02, 0x38, 0x20, 0x8f, 0x00, 0x00, 0x00, 0x00, 0x0a, 0x00, 0x00, 0x00];
      byte[] settings = Convert.FromHexString("920080120703B808DA0A0E018C08B8080000DA0A0000");
      byte[] value = [0x81, 0x05, 0x3e, 0x14, 0x00, 0x01, 0x00];
      byte[] trailer = Convert.FromHexString(ShortPageTrailer);
      byte[] data = [.. unframed, .. settings, .. value, .. trailer, .. new byte[13], 0x0a, 0x80, 0x2e, 0x01, 0x10, 0x80, 0x04, 0x61, 0x00];

      var parser = new OriginOpjuParser();
      var read = Bind<Func<byte[], int, int, OriginOpjuParser.WindowRecord, bool, (int, int)>>("ReadWorksheetPageEnd", parser);
      int anchor = unframed.Length;
      int trailerOffset = anchor + settings.Length + value.Length;
      int separatorOffset = trailerOffset + trailer.Length;
      Assert.Equal((trailerOffset, separatorOffset + 14), read(data, 0, data.Length, Window, true));

      Assert.Equal(new[] { anchor, anchor + 2, anchor + 22, trailerOffset, separatorOffset }, parser.Records.Select(r => r.Offset));
      var empty = Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[0]);
      Assert.Equal(0x92, empty.Tag);
      Assert.Empty(empty.Payload.ToArray());
      var settingsRecord = Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[1]);
      Assert.Equal(0x80, settingsRecord.Tag);
      Assert.Equal(settings[4..], settingsRecord.Payload.ToArray());
      var valueRecord = Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[2]);
      Assert.Equal(0x81, valueRecord.Tag);
      Assert.Equal(value[2..], valueRecord.Payload.ToArray());
      var pageTrailer = Assert.IsType<OriginOpjuParser.PageTrailer>(parser.Records[3]);
      Assert.Equal(trailer, pageTrailer.Payload.ToArray());
      Assert.IsType<OriginOpjuParser.Separator000ARecord>(parser.Records[4]);
    }

    /// <summary>Without the anchor pair the page ending of a compressed page section is still the known constant.</summary>
    [Fact]
    public void CompressedPageEndWithoutTheAnchorPairKeepsTheKnownPageTrailer()
    {
      byte[] trailer = Convert.FromHexString(StandardPageTrailer);
      byte[] data = [0x12, 0x34, .. trailer, .. new byte[13], 0x0a, 0x80, 0x2e, 0x01, 0x10, 0x80, 0x04, 0x61, 0x00];
      var parser = new OriginOpjuParser();
      var read = Bind<Func<byte[], int, int, OriginOpjuParser.WindowRecord, bool, (int, int)>>("ReadWorksheetPageEnd", parser);
      Assert.Equal((2, data.Length - 8), read(data, 0, data.Length, Window, true));
      var pageTrailer = Assert.IsType<OriginOpjuParser.PageTrailer>(parser.Records[0]);
      Assert.Equal(trailer, pageTrailer.Payload.ToArray());
      Assert.IsType<OriginOpjuParser.Separator000ARecord>(parser.Records[1]);
    }

    /// <summary>The byte left out of the content of a column designation is a TLV tag. The long name field behind it is
    /// framed by the variable length byte counts that follow the tag rather than by a single length byte.</summary>
    [Theory]
    [InlineData(0x9a)]
    [InlineData(0xa2)]
    [InlineData(0x99)]
    public void LongNameFieldTagIsRetainedAsTaggedRecord(byte tag)
    {
      byte[] header = [0x01, 0x10, 0x80, 0x04, 0x61, 0x00, 0x0b, 0x01];
      byte[] content = [.. header, 0x80, 0x01, 0x0a, 0x83, 0x01, 0x47,
          0x88, 0x01, 0x09, 0x8d, 0x01, 0x43, 0xbf, 0xbf, 0xbf, 0xbf, 0xbf, 0xbf];
      byte[] data = [0x80, (byte)(content.Length + 1), .. content, tag, 0x00, 0x02, 0x01, 0x00, 0x0a, 0x00];
      int tagOffset = 2 + content.Length;
      var parser = new OriginOpjuParser();
      int position = 0;
      Bind<ReadDesignation>("ReadColumnDesignation", parser)(data, ref position, data.Length, Window, 7);

      var tagRecord = Assert.IsType<OriginOpjuParser.LongNameFieldTagRecord>(parser.Records.Single(r => r.Offset == tagOffset));
      Assert.Equal(tag, tagRecord.Tag);
      Assert.Equal(new byte[] { tag }, tagRecord.Payload.ToArray());
      Assert.Equal(tagOffset + 1, tagRecord.NextOffset);
      using var writer = new StringWriter();
      tagRecord.Dump(writer);
      Assert.StartsWith($"{tagOffset:X8}: TLV Tag={tag:X2} Long name field", writer.ToString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AlternatePageTrailerRequiresExactBytesAndCompleteBoundedSeparator(int corruption)
    {
      var trailer = Convert.FromHexString(AlternatePageTrailer);
      byte[] data = [.. trailer, .. new byte[13], 0x0a];
      int end = data.Length;
      if (corruption == 0)
        data[trailer.Length - 1] ^= 0x01;
      else if (corruption == 1)
        data[trailer.Length + 4] = 0x01;
      else if (corruption == 2)
        data[^1] = 0x00;
      else
        --end;
      var parser = new OriginOpjuParser();
      var read = Bind<Func<byte[], int, int, OriginOpjuParser.WindowRecord, bool, (int, int)>>("ReadWorksheetPageEnd", parser);
      Assert.Throws<InvalidDataException>(() => read(data, 0, end, Window, false));
      Assert.Empty(parser.Records);
    }

    [Theory]
    [InlineData("9AD501010954524545")]
    [InlineData("A2000201010A00")]
    [InlineData("A2000201000000")]
    public void TruncatedMetadataAndMalformedTextAreRejected(string hex)
    {
      var data = Convert.FromHexString(hex);
      Assert.Throws<InvalidDataException>(() =>
          Bind<ReadLongName>("ReadColumnLongName")(data, 0, data.Length, Window, 1, out _));
    }
  }
}
