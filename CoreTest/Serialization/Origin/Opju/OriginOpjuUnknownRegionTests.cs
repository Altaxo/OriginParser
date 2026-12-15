using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  public class OriginOpjuUnknownRegionTests
  {
    [Fact]
    public void FillGapsInsertsParentsAndUnknownBytesInFileOrder()
    {
      byte[] data = { 0x11, 0x80, 0x07, 0x01, 0x10, 0x81, 0x00, 0x82, 0x00, 0x22,
                      0x33, 0x80, 0x05, 0x83, 0x00, 0x84, 0x00, 0x44 };
      var parser = new OriginOpjuParser();
      var known = new OriginOpjuParser.UnknownRegionRecord { Offset = 10, Payload = data.AsMemory(10, 1) };
      parser.Records.Add(known);

      parser.FillUpWithUnknownRegionRecords(data);

      Assert.Equal(new[] { 0, 1, 9, 10, 11, 17 }, parser.Records.Select(r => r.Offset));
      Assert.Equal(new[] { 1, 9, 10, 11, 17, 18 }, parser.Records.Select(r => r.NextOffset));
      Assert.Same(known, parser.Records[3]);
      Assert.Equal(new byte[] { 0x11 }, Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parser.Records[0]).Payload.ToArray());
      var first = Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[1]);
      Assert.Equal(new byte[] { 0x01, 0x10 }, first.SubHeader.ToArray());
      Assert.Equal(new byte[] { 0x81, 0x82 }, first.Children.Cast<OriginOpjuParser.TLVRecord>().Select(c => c.Tag));
      var second = Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[4]);
      Assert.Empty(second.SubHeader.ToArray());
      Assert.Equal(new byte[] { 0x83, 0x84 }, second.Children.Cast<OriginOpjuParser.TLVRecord>().Select(c => c.Tag));
      parser.FillUpWithUnknownRegionRecords(data);
      Assert.Equal(6, parser.Records.Count);
    }

    [Fact]
    public void ParentRecognizesTwoByteTagChildAndKeepsPayloadSeparate()
    {
      byte[] data = { 0x80, 0x0D, 0x01, 0x10, 0xC0, 0x35, 0x02, 0x5F, 0x41, 0x81, 0x00, 0x82, 0x01, 0xAA };

      var parent = OriginOpjuParser.ParentRecord.Read(data, 0);

      var record = Assert.IsType<OriginOpjuParser.TwoByteTLVRecord>(parent.Children[0]);
      Assert.Equal(0xC0, record.Tag);
      Assert.Equal(0x35, record.SecondTag);
      Assert.Equal(new byte[] { 0x5F, 0x41 }, record.Payload.ToArray());
      Assert.Equal(9, record.NextOffset);
      Assert.Equal(new byte[] { 0x81, 0x82 }, parent.Children.Skip(1).Cast<OriginOpjuParser.TLVRecord>().Select(child => child.Tag));
    }

    [Fact]
    public void CandidateParentRecognizesTwoByteTagAndContinuesWithFollowingChildren()
    {
      byte[] data = { 0x80, 0x14, 0x01, 0x10, 0x81, 0x01, 0x07, 0x83, 0x02, 0x7E, 0x40,
                      0xC3, 0x66, 0x03, 0x7B, 0x40, 0x01, 0x85, 0x02, 0x3A, 0x40 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      var parent = Assert.IsType<OriginOpjuParser.ParentRecord>(Assert.Single(parser.Records));
      Assert.Equal(4, parent.Children.Count);
      var record = Assert.IsType<OriginOpjuParser.TwoByteTLVRecord>(parent.Children[2]);
      Assert.Equal(11, record.Offset);
      Assert.Equal(0xC3, record.Tag);
      Assert.Equal(0x66, record.SecondTag);
      Assert.Equal(new byte[] { 0x7B, 0x40, 0x01 }, record.Payload.ToArray());
      Assert.Equal(17, record.NextOffset);
      Assert.Equal(0x85, Assert.IsType<OriginOpjuParser.TLVRecord>(parent.Children[3]).Tag);
      using var writer = new StringWriter();
      parent.Dump(writer);
      Assert.Contains("0000000B: TLV Tag=C3 66 Len=03 Content=7B 40 01", writer.ToString());
    }

    [Theory]
    [InlineData(0x04, 0x85)]
    [InlineData(0x03, 0x40)]
    public void CandidateParentRetainsUnprovenTwoByteTagAsUnknown(byte length, byte followingTag)
    {
      byte[] data = { 0x80, 0x14, 0x01, 0x10, 0x81, 0x01, 0x07, 0x83, 0x02, 0x7E, 0x40,
                      0xC3, 0x66, length, 0x7B, 0x40, 0x01, followingTag, 0x02, 0x3A, 0x40 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      var parent = Assert.IsType<OriginOpjuParser.ParentRecord>(Assert.Single(parser.Records));
      var tail = Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parent.Children[2]);
      Assert.Equal(data.AsSpan(11).ToArray(), tail.Payload.ToArray());
      Assert.Equal(data.Length, tail.NextOffset);
    }

    [Fact]
    public void GraphPropertyBlockIsBoundedBeforeSearchingForAnotherParent()
    {
      byte[] data = { 0x80, 0x09, 0x03, 0x00, 0x00, 0x1F, 0x81, 0x00, 0x82, 0x00,
                      0xA6, 0x00, 0x0A, 0x00, 0x08, 0x01,
                      0x80, 0x05, 0x81, 0x00, 0x82, 0x00, 0x22, 0x0A,
                      0x80, 0x05, 0x81, 0x00, 0x82, 0x00 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.Equal(new[] { 0, 10, 14, 24 }, parser.Records.Select(record => record.Offset));
      Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[0]);
      Assert.Equal(new byte[] { 0xA6, 0x00, 0x0A, 0x00 }, Assert.IsType<OriginOpjuParser.GraphPropertyBlockPrefixRecord>(parser.Records[1]).Payload.ToArray());
      var block = Assert.IsType<OriginOpjuParser.VariableLengthPrefixedRecord>(parser.Records[2]);
      Assert.Equal(data.AsSpan(14, 10).ToArray(), block.Payload.ToArray());
      Assert.Equal(24, block.NextOffset);
      Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[3]);
    }

    [Theory]
    [InlineData(0x0A, 0x00, 0x08, 0x00)]
    [InlineData(0x0A, 0x00, 0x09, 0x0A)]
    [InlineData(0xA0, 0x00, 0x08, 0x0A)]
    public void InvalidGraphPropertyFramingIsNotRecognized(byte marker, byte padding, byte length, byte terminator)
    {
      byte[] data = { 0x80, 0x09, 0x03, 0x00, 0x00, 0x1F, 0x81, 0x00, 0x82, 0x00,
                      0xA6, 0x00, marker, padding, length, 0x01, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, terminator };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[0]);
      Assert.Equal(data.AsSpan(10).ToArray(), Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parser.Records[1]).Payload.ToArray());
      Assert.Equal(2, parser.Records.Count);
    }

    [Fact]
    public void CandidateWithMultiByteLengthRetainsUnknownTailAndAccurateDumpOffsets()
    {
      var data = new byte[132];
      data[1] = 0x80;
      data[2] = 0x80;
      data[3] = 0x01;
      data[4] = 0x81;
      data[5] = 0x00;
      data[6] = 0x82;
      data[7] = 0x00;
      data[8] = 0xC0;
      data[9] = 0xFF;
      data[10] = 0xA9;
      data[11] = 0xFF;
      var parser = new OriginOpjuParser();

      Assert.True(parser.IsValidParentTLVRecord(data, 1, 130));
      Assert.False(parser.IsValidParentTLVRecord(data, 1, 129));
      parser.FillUpUnknownRegion(data, 1, 130);

      var parent = Assert.IsType<OriginOpjuParser.ParentRecord>(Assert.Single(parser.Records));
      Assert.Equal(128, parent.DeclaredLength);
      Assert.Equal(4, parent.FirstChildOffset);
      Assert.Equal(131, parent.NextOffset);
      Assert.Equal(new[] { 4, 6, 8, 10 }, parent.Children.Select(c => c.Offset));
      Assert.IsType<OriginOpjuParser.TwoByteBreakerRecord>(parent.Children[2]);
      Assert.Equal(data.AsSpan(10, 121).ToArray(), Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parent.Children[3]).Payload.ToArray());
      using var writer = new StringWriter();
      parent.Dump(writer);
      var dump = writer.ToString();
      Assert.Contains("00000001: PARENT Tag=80 Len=80 01 (80) Children=4", dump);
      Assert.Contains("0000000A: UnknownRegionRecord A9 FF", dump);
    }

    [Theory]
    [InlineData(new byte[] { 0x80, 0x05, 0x81, 0x00, 0x82, 0x00 }, true)]
    [InlineData(new byte[] { 0x81, 0x05, 0x81, 0x00, 0x82, 0x00 }, false)]
    [InlineData(new byte[] { 0x80, 0x80 }, false)]
    [InlineData(new byte[] { 0x80, 0xFF, 0xFF, 0xFF, 0xFF, 0x10, 0x81, 0x00, 0x82, 0x00 }, false)]
    [InlineData(new byte[] { 0x80, 0x06, 0x81, 0x00, 0x82, 0x00 }, false)]
    [InlineData(new byte[] { 0x80, 0x05, 0x81, 0x00, 0x82, 0x01 }, false)]
    [InlineData(new byte[] { 0x80, 0x05, 0x01, 0x10, 0x81, 0x00 }, false)]
    [InlineData(new byte[] { 0x80, 0x05, 0x05, 0x81, 0x00, 0x82 }, false)]
    [InlineData(new byte[] { 0x80, 0x05, 0x81, 0x00, 0xC0, 0xFF }, false)]
    public void ValidityRequiresTwoCompleteChildrenWithinTheRegion(byte[] data, bool expected)
    {
      var parser = new OriginOpjuParser();
      Assert.Equal(expected, parser.IsValidParentTLVRecord(data, 0, data.Length));
    }

    [Fact]
    public void InvalidCandidatesArePreservedAndLaterCandidatesAreFound()
    {
      byte[] data = { 0x80, 0xFF, 0x80, 0x05, 0x81, 0x00, 0x82, 0x00, 0x80 };
      var parser = new OriginOpjuParser();
      parser.FillUpWithUnknownRegionRecords(data);
      Assert.Equal(new[] { 0, 2, 8 }, parser.Records.Select(r => r.Offset));
      Assert.Equal(new byte[] { 0x80, 0xFF }, Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parser.Records[0]).Payload.ToArray());
      Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[1]);
      Assert.Equal(new byte[] { 0x80 }, Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parser.Records[2]).Payload.ToArray());
    }

    [Theory]
    [InlineData(new byte[] { 0xAA, 0x00, 0x80, 0x05, 0x03, 0x32, 0x34, 0x30, 0x8E, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x00, 0x00 }, 2, 4)]
    [InlineData(new byte[] { 0x85, 0x06, 0x25, 0x28, 0x3F, 0x59, 0x29, 0x00, 0x0A, 0x00, 0x00, 0x00 }, 1, 0)]
    [InlineData(new byte[] { 0x85, 0x06, 0x25, 0x28, 0x3F, 0x58, 0x29, 0x00, 0x0A, 0x00, 0x00, 0x00 }, 1, 0)]
    [InlineData(new byte[] { 0x85, 0x0B, 0x5A, 0x65, 0x69, 0x74, 0x20, 0x5B, 0x6D, 0x69, 0x6E, 0x5D, 0x00, 0x0A, 0x00, 0x00, 0x00 }, 1, 0)]
    public void ParentTrailingRecordsAreFramedThroughTheirTerminator(byte[] tail, int tlvCount, int zeroCount)
    {
      byte[] parent = { 0x80, 0x05, 0x81, 0x00, 0x82, 0x00 };
      var data = parent.Concat(tail).Concat(parent).ToArray();
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[0]);
      int position = parent.Length;
      for (int i = 0; i < tlvCount; ++i)
      {
        var record = Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[i + 1]);
        Assert.Equal(position, record.Offset);
        Assert.Equal(data[position], record.Tag);
        Assert.Equal(data.AsSpan(position + 2, data[position + 1]).ToArray(), record.Payload.ToArray());
        position = record.NextOffset;
      }
      int index = tlvCount + 1;
      if (zeroCount > 0)
      {
        var filler = Assert.IsType<OriginOpjuParser.ZeroBytesFillerRecord>(parser.Records[index++]);
        Assert.Equal(position, filler.Offset);
        Assert.Equal(new byte[zeroCount], filler.Payload.ToArray());
        position = filler.NextOffset;
      }
      var separator = Assert.IsType<OriginOpjuParser.Separator000ARecord>(parser.Records[index++]);
      Assert.Equal(position, separator.Offset);
      Assert.Equal(new byte[] { 0x0A, 0, 0, 0 }, separator.Payload.ToArray());
      Assert.Equal(parent.Length + tail.Length, separator.NextOffset);
      Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[index++]);
      Assert.Equal(index, parser.Records.Count);
    }

    [Fact]
    public void TrailingRunCanFollowAnAlreadyParsedParentAtAGapBoundary()
    {
      byte[] data = { 0x80, 0x05, 0x81, 0x00, 0x82, 0x00,
                      0x85, 0x01, 0x42, 0x0A, 0x00, 0x00, 0x00,
                      0x80, 0x05, 0x81, 0x00, 0x82, 0x00 };
      var parser = new OriginOpjuParser();
      parser.FillUpUnknownRegion(data, 0, 6);
      parser.FillUpUnknownRegion(data, 13, 6);
      var first = Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[0]);
      var last = Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[1]);

      parser.FillUpWithUnknownRegionRecords(data);
      parser.FillUpWithUnknownRegionRecords(data);

      Assert.Equal(new[] { 0, 6, 9, 13 }, parser.Records.Select(record => record.Offset));
      Assert.Same(first, parser.Records[0]);
      Assert.Equal(0x85, Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[1]).Tag);
      Assert.Equal(new byte[] { 0x0A, 0, 0, 0 }, Assert.IsType<OriginOpjuParser.Separator000ARecord>(parser.Records[2]).Payload.ToArray());
      Assert.Same(last, parser.Records[3]);
    }

    [Theory]
    [InlineData(new byte[] { 0x85, 0x06, 0x25, 0x28, 0x3F, 0x59, 0x29, 0x00, 0x0A, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x85, 0x06, 0x25, 0x28, 0x3F, 0x59, 0x29, 0x00, 0x0A, 0x00, 0x01, 0x00 })]
    [InlineData(new byte[] { 0x85, 0x80, 0x01, 0x0A, 0x00, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x85, 0x08, 0x25, 0x0A, 0x00, 0x00, 0x00 })]
    public void InvalidParentTrailingRunsRemainUnknown(byte[] tail)
    {
      byte[] parent = { 0x80, 0x05, 0x81, 0x00, 0x82, 0x00 };
      var data = parent.Concat(tail).ToArray();
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.Equal(2, parser.Records.Count);
      Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[0]);
      Assert.Equal(tail, Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parser.Records[1]).Payload.ToArray());
    }

    [Fact]
    public void TerminatedRunWithoutPrecedingParentRemainsUnknown()
    {
      byte[] data = { 0x85, 0x01, 0x42, 0x0A, 0x00, 0x00, 0x00 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.Equal(data, Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(Assert.Single(parser.Records)).Payload.ToArray());
    }

    [Fact]
    public void PageSectionGroupIsFramedAsRecordsFollowedBySeparator()
    {
      byte[] data = { 0x11,
                      0x92, 0x00, 0x80, 0x04, 0x02, 0x38, 0x20, 0x8F,
                      0x00, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x00, 0x00,
                      0x80, 0x05, 0x81, 0x00, 0x82, 0x00, 0x22 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 1, 16);

      Assert.Equal(new[] { 1, 3, 9 }, parser.Records.Select(r => r.Offset));
      Assert.Equal(new[] { 3, 9, 17 }, parser.Records.Select(r => r.NextOffset));
      Assert.Equal(0x92, Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[0]).Tag);
      Assert.Empty(Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[0]).Payload.ToArray());
      Assert.Equal(new byte[] { 0x02, 0x38, 0x20, 0x8F }, Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[1]).Payload.ToArray());
      Assert.Equal(data.AsSpan(9, 8).ToArray(), Assert.IsType<OriginOpjuParser.Separator000ARecord>(parser.Records[2]).Payload.ToArray());
    }

    [Fact]
    public void GraphCompressedSettingsAreFramedInRealFixture()
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfWindows", "OneGraph.opju");
      byte[] data = File.ReadAllBytes(path);
      var parser = new OriginOpjuParser();
      using (var stream = File.OpenRead(path))
        parser.ParseIntoRecords(stream);
      parser.FillUpWithUnknownRegionRecords(data);
      parser.FillUpWithUnknownRegionRecords(data);

      var record = Assert.IsType<OriginOpjuParser.GraphCompressedSettingsRecord>(parser.Records.Single(r => r.Offset == 0x58A));
      Assert.Equal(546u, record.UncompressedLength);
      Assert.Equal(data.AsSpan(0x58F, 149).ToArray(), record.CompressedData.ToArray());
      Assert.Equal(data.AsSpan(0x58A, 154).ToArray(), record.Payload.ToArray());
      Assert.Equal(0x624, record.NextOffset);
      var padding = Assert.IsType<OriginOpjuParser.ZeroBytesFillerRecord>(parser.Records.Single(r => r.Offset == 0x624));
      Assert.Equal(new byte[3], padding.Payload.ToArray());
      Assert.Equal(0x627, padding.NextOffset);
      Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records.Single(r => r.Offset == 0x627));
    }

    [Fact]
    public void GraphCompressedSettingsAllowSingleByteLengths()
    {
      byte[] data = { 0x92, 0x00, 0x80, 0x11, 0x07, 0x03, 0xE7, 0x00, 0x1D, 0x01, 0x22, 0x02,
                      0x8C, 0x01, 0xE7, 0x80, 0x04, 0x1D, 0x01, 0x00, 0x00,
                      0x81, 0x05, 0x06, 0x50, 0x48, 0x45, 0x4C, 0x4C, 0x4F, 0x00, 0x00, 0x00 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.Equal(new[] { 0, 2, 21, 30 }, parser.Records.Select(record => record.Offset));
      var record = Assert.IsType<OriginOpjuParser.GraphCompressedSettingsRecord>(parser.Records[2]);
      Assert.Equal(5u, record.UncompressedLength);
      Assert.Equal(data.AsSpan(24, 6).ToArray(), record.CompressedData.ToArray());
      Assert.Equal(new byte[3], Assert.IsType<OriginOpjuParser.ZeroBytesFillerRecord>(parser.Records[3]).Payload.ToArray());
    }

    [Theory]
    [InlineData(24, 0x00)] // Invalid LZ4 token.
    [InlineData(30, 0x01)] // Non-zero padding.
    [InlineData(22, 0x07)] // Wrong uncompressed length.
    [InlineData(23, 0x09)] // Wrong compressed length.
    [InlineData(5, 0x04)] // Unrecognized settings header.
    public void InvalidGraphCompressedSettingsAreNotRecognized(int index, byte value)
    {
      byte[] data = { 0x92, 0x00, 0x80, 0x11, 0x07, 0x03, 0xE7, 0x00, 0x1D, 0x01, 0x22, 0x02,
                      0x8C, 0x01, 0xE7, 0x80, 0x04, 0x1D, 0x01, 0x00, 0x00,
                      0x81, 0x05, 0x06, 0x50, 0x48, 0x45, 0x4C, 0x4C, 0x4F, 0x00, 0x00, 0x00 };
      data[index] = value;
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.DoesNotContain(parser.Records, record => record is OriginOpjuParser.GraphCompressedSettingsRecord);
    }

    [Theory]
    [InlineData(22)]
    [InlineData(23)]
    [InlineData(29)]
    [InlineData(32)]
    public void GraphCompressedSettingsMustFitInsideGap(int end)
    {
      byte[] data = { 0x92, 0x00, 0x80, 0x11, 0x07, 0x03, 0xE7, 0x00, 0x1D, 0x01, 0x22, 0x02,
                      0x8C, 0x01, 0xE7, 0x80, 0x04, 0x1D, 0x01, 0x00, 0x00,
                      0x81, 0x05, 0x06, 0x50, 0x48, 0x45, 0x4C, 0x4C, 0x4F, 0x00, 0x00, 0x00 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, end);

      Assert.DoesNotContain(parser.Records, record => record is OriginOpjuParser.GraphCompressedSettingsRecord);
      Assert.All(parser.Records, record => Assert.True(record.NextOffset <= end));
    }

    [Fact]
    public void MatrixPageSectionGroupIsFramedAndZeroBytesBecomeFiller()
    {
      byte[] data = { 0xA9, 0x00, 0x80, 0x03, 0x01, 0x31, 0x90, 0x00, 0x00, 0x00, 0x00, 0x33 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, 11);

      Assert.Equal(new[] { 0, 2, 7 }, parser.Records.Select(r => r.Offset));
      Assert.Equal(0xA9, Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[0]).Tag);
      Assert.Equal(new byte[] { 0x01, 0x31, 0x90 }, Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[1]).Payload.ToArray());
      Assert.Equal(new byte[] { 0, 0, 0, 0 }, Assert.IsType<OriginOpjuParser.ZeroBytesFillerRecord>(parser.Records[2]).Payload.ToArray());
    }

    [Fact]
    public void PageSectionGroupYieldsToCandidateParentBehindTheAnchor()
    {
      byte[] data = { 0x92, 0x00, 0x80, 0x05, 0x81, 0x00, 0x82, 0x00 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.Equal(new[] { 0, 2 }, parser.Records.Select(r => r.Offset));
      Assert.Equal(0x92, Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[0]).Tag);
      Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[1]);
    }

    [Fact]
    public void PageSectionGroupStopsAtRecordWithMultiByteLength()
    {
      var data = new byte[27];
      data[0] = 0x92;
      data[2] = 0x80;
      data[3] = 0x12;
      data[22] = 0x81;
      data[23] = 0x86;
      data[24] = 0x04;
      data[25] = 0xAA;
      data[26] = 0xAA;
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.Equal(new[] { 0, 2, 22 }, parser.Records.Select(r => r.Offset));
      Assert.Equal(0x12, Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[1]).Payload.Length);
      Assert.Equal(data.AsSpan(22, 5).ToArray(), Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parser.Records[2]).Payload.ToArray());
    }

    [Fact]
    public void ZeroLengthRecordThatIsNotAPageSectionAnchorStaysUnrecognized()
    {
      byte[] data = { 0x88, 0x00, 0x6E, 0x86, 0x01, 0xCD };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.Single(parser.Records);
      Assert.Equal(data, Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parser.Records[0]).Payload.ToArray());
    }

    [Fact]
    public void TLVDumpContinuationLinesUseTheOffsetOfThePayload()
    {
      var data = new byte[19];
      data[0] = 0x81;
      data[1] = 0x11;
      var record = new OriginOpjuParser.TLVRecord { Offset = 0, Tag = 0x81, Payload = data.AsMemory(2, 17) };

      using var writer = new StringWriter();
      record.Dump(writer);

      Assert.Contains("00000010: ", writer.ToString());
    }

    [Fact]
    public void RegionBoundsAndOverlapsAreRejected()
    {
      var parser = new OriginOpjuParser();
      byte[] data = new byte[4];
      parser.Records.Add(new OriginOpjuParser.UnknownRegionRecord { Offset = 1, Payload = data.AsMemory(1, 2) });
      Assert.Throws<ArgumentOutOfRangeException>(() => parser.IsValidParentTLVRecord(data, -1, 1));
      Assert.Throws<ArgumentOutOfRangeException>(() => parser.IsValidParentTLVRecord(data, 3, 2));
      Assert.Throws<ArgumentOutOfRangeException>(() => parser.FillUpUnknownRegion(data, 0, -1));
      Assert.Throws<ArgumentException>(() => parser.FillUpUnknownRegion(data, 0, 2));
      Assert.Throws<ArgumentException>(() => parser.FillUpUnknownRegion(data, 2, 1));
      Assert.Single(parser.Records);
    }
  }
}
