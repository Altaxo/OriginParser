using System;
using System.Collections.Generic;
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
      Assert.False(known.FilledFlag);
      Assert.All(parser.Records.Where(record => record != known), record => Assert.True(record.FilledFlag));
      Assert.All(first.Children.Concat(second.Children), record => Assert.True(record.FilledFlag));
      Assert.False(new OriginOpjuParser.UnknownRegionRecord { Offset = 0, Payload = data }.FilledFlag);
      parser.FillUpWithUnknownRegionRecords(data);
      Assert.Equal(6, parser.Records.Count);
      Assert.False(known.FilledFlag);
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
    public void VariableLengthBlockWith76BytePayloadIsFramed()
    {
      byte[] data = new byte[79];
      data[0] = 0x4C;
      byte[] marker = [0x03, 0x00, 0x01, 0x00, 0x01, 0x00, 0x48];
      marker.CopyTo(data, 1);
      for (int i = 8; i < 77; ++i)
        data[i] = 0x22;
      data[77] = 0x00;
      data[78] = 0x0A;
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      var block = Assert.IsType<OriginOpjuParser.VariableLengthPrefixedRecord>(Assert.Single(parser.Records));
      Assert.Equal(1, block.NumberOfLengthBytes);
      Assert.Equal(data.Length, block.NextOffset);
      Assert.Equal(79, block.Payload.Length);
    }

    [Fact]
    public void ProvenImplicitAnchorsAreFramedInGraphTail()
    {
      byte[] data = { 0x85, 0xC0, 0xFF, 0x02, 0x00, 0x41,
                      0x8C, 0xC2, 0x01, 0x81, 0x01, 0x03 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      var implicit85 = Assert.IsType<OriginOpjuParser.ImplicitLengthTLVRecord>(parser.Records[0]);
      Assert.Equal(0x85, implicit85.Tag);
      Assert.Equal(1, implicit85.NextOffset);

      var c0 = Assert.IsType<OriginOpjuParser.TwoByteTLVRecord>(parser.Records[1]);
      Assert.Equal(0xC0, c0.Tag);
      Assert.True(c0.HasLength);
      Assert.Equal(new byte[] { 0x00, 0x41 }, c0.Payload.ToArray());

      var implicit8C = Assert.IsType<OriginOpjuParser.ImplicitLengthTLVRecord>(parser.Records[2]);
      Assert.Equal(0x8C, implicit8C.Tag);
      var c2 = Assert.IsType<OriginOpjuParser.TwoByteTLVRecord>(parser.Records[3]);
      Assert.Equal(0xC2, c2.Tag);
      Assert.Equal(0x01, c2.SecondTag);
      Assert.False(c2.HasLength);
    }

    [Fact]
    public void StandaloneGraph81BlockUsesVariableCompressedAndUncompressedLengths()
    {
      byte[] data = { 0x81, 0x05, 0x06, 0x50, 0x11, 0x22, 0x33, 0x44, 0x55, 0x00, 0x00, 0x00 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      var block = Assert.IsType<OriginOpjuParser.GraphCompressedSettingsRecord>(parser.Records[0]);
      Assert.Equal(5u, block.UncompressedLength);
      Assert.Equal(new byte[] { 0x50, 0x11, 0x22, 0x33, 0x44, 0x55 }, block.CompressedData.ToArray());
      Assert.Equal(9, block.NextOffset);
      Assert.IsType<OriginOpjuParser.ZeroBytesFillerRecord>(parser.Records[1]);
    }

    [Fact]
    public void NinetyOneZeroAIntroducesAProvenVariableLengthBlock()
    {
      byte[] data = new byte[182];
      data[0] = 0x91;
      data[1] = 0x0A;
      data[2] = 0xB1;
      data[3] = 0x01;
      data[^1] = 0x0A;
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      var breaker = Assert.IsType<OriginOpjuParser.TwoByteBreakerRecord>(parser.Records[0]);
      Assert.Equal(new byte[] { 0x91, 0x0A }, breaker.Payload.ToArray());
      var block = Assert.IsType<OriginOpjuParser.VariableLengthPrefixedRecord>(parser.Records[1]);
      Assert.Equal(2, block.NumberOfLengthBytes);
      Assert.Equal(2, block.Offset);
      Assert.Equal(data.Length, block.NextOffset);
    }

    [Fact]
    public void ZeroPaddedNinetyOneZeroABreakerExposesFollowingParent()
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfWindows", "OneEmptyWorksheet_OneFunction.opju");
      byte[] data = File.ReadAllBytes(path);
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0x2C8B, 0x2CC4 - 0x2C8B);

      Assert.Equal(2, parser.Records.Count);
      var breaker = Assert.IsType<OriginOpjuParser.TwoByteBreakerRecord>(parser.Records[0]);
      Assert.Equal(new byte[] { 0x91, 0x0A, 0x00, 0x00 }, breaker.Payload.ToArray());
      var parent = Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[1]);
      Assert.Equal(0x2C8F, parent.Offset);
      Assert.Equal(0x34, parent.DeclaredLength);
      Assert.Equal(new byte[] { 0x03, 0x00, 0x00, 0x07 }, parent.SubHeader.ToArray());
      Assert.Equal(0x2CC4, parent.NextOffset);
      Assert.Equal(6, parent.Children.Count);
    }

    [Fact]
    public void ZeroPaddedBreakerKeepsSeparatorBeforeFollowingParent()
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfWindows", "OneEmptyWorksheet_OneFunction.opju");
      byte[] data = File.ReadAllBytes(path);
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0x3109, 0x31B7 - 0x3109);

      Assert.Equal(3, parser.Records.Count);
      var breaker = Assert.IsType<OriginOpjuParser.TwoByteBreakerRecord>(parser.Records[0]);
      Assert.Equal(new byte[] { 0x91, 0x0A, 0x00, 0x00 }, breaker.Payload.ToArray());
      var separator = Assert.IsType<OriginOpjuParser.Separator000ARecord>(parser.Records[1]);
      Assert.Equal(0x310D, separator.Offset);
      Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A }, separator.Payload.ToArray());
      var parent = Assert.IsType<OriginOpjuParser.ParentRecord>(parser.Records[2]);
      Assert.Equal(0x3113, parent.Offset);
      Assert.Equal(0xA2, parent.DeclaredLength);
      Assert.Equal(new byte[] { 0x01, 0x01 }, parent.SubHeader.ToArray());
      Assert.Equal(0x31B7, parent.NextOffset);

      var childRun = parent.Children.Where(child => child.Offset >= 0x3191).ToArray();
      Assert.Equal(new[] { 0x3191, 0x3194, 0x3197, 0x319B, 0x319F, 0x31A3, 0x31A7, 0x31B1 },
                   childRun.Select(child => child.Offset));
      Assert.All(childRun, child => Assert.IsType<OriginOpjuParser.TLVRecord>(child));
      Assert.Equal(new byte[] { 0xB3, 0x84, 0xA6, 0x8F, 0x83, 0x83, 0x8D, 0x81 },
                   childRun.Cast<OriginOpjuParser.TLVRecord>().Select(child => child.Tag));
      Assert.Equal(new byte[] { 0x0F }, childRun[0].Payload.ToArray());
      Assert.Equal(0x31B7, childRun[^1].NextOffset);

      var directParent = OriginOpjuParser.ParentRecord.Read(data, 0x3113);
      Assert.Equal(parent.Children.Select(child => child.Offset), directParent.Children.Select(child => child.Offset));
    }

    [Fact]
    public void BFBFIsTwoByteTLVWithOptionalLowByteLength()
    {
      byte[] data = { 0xBF, 0xBF, 0x05, 0x01, 0x02, 0x03, 0x04, 0x05,
                      0xBF, 0xBF, 0x81, 0x00 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      var loaded = Assert.IsType<OriginOpjuParser.TwoByteTLVRecord>(parser.Records[0]);
      Assert.Equal(0xBF, loaded.Tag);
      Assert.Equal(0xBF, loaded.SecondTag);
      Assert.True(loaded.HasLength);
      Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 }, loaded.Payload.ToArray());
      Assert.Equal(8, loaded.NextOffset);

      var unlengthened = Assert.IsType<OriginOpjuParser.TwoByteTLVRecord>(parser.Records[1]);
      Assert.False(unlengthened.HasLength);
      Assert.Empty(unlengthened.Payload.ToArray());
      Assert.Equal(10, unlengthened.NextOffset);
      Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[2]);
    }

    [Fact]
    public void C0FFIsTwoByteTLVWithOptionalLowByteLength()
    {
      byte[] data = { 0xC0, 0xFF, 0x05, 0x01, 0x02, 0x03, 0x04, 0x05,
                      0xC0, 0xFF, 0x81, 0x00 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      var loaded = Assert.IsType<OriginOpjuParser.TwoByteTLVRecord>(parser.Records[0]);
      Assert.Equal(0xC0, loaded.Tag);
      Assert.Equal(0xFF, loaded.SecondTag);
      Assert.True(loaded.HasLength);
      Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 }, loaded.Payload.ToArray());
      Assert.Equal(8, loaded.NextOffset);

      var unlengthened = Assert.IsType<OriginOpjuParser.TwoByteTLVRecord>(parser.Records[1]);
      Assert.False(unlengthened.HasLength);
      Assert.Empty(unlengthened.Payload.ToArray());
      Assert.Equal(10, unlengthened.NextOffset);
      Assert.IsType<OriginOpjuParser.TLVRecord>(parser.Records[2]);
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


    [Fact]
    public void AfTagWithTwoBytePayloadIsFramedInFunctionFixture()
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfWindows", "OneEmptyWorksheet_OneFunction.opju");
      byte[] data = File.ReadAllBytes(path);
      var records = new OriginOpjuParser().ParseIntoRecords(data);

      var af = Assert.IsType<OriginOpjuParser.TLVRecord>(records.Single(record => record.Offset == 0x32A9));
      Assert.Equal(0xAF, af.Tag);
      Assert.Equal(new byte[] { 0x80, 0x3F }, af.Payload.ToArray());
      Assert.Equal(0x32AD, af.NextOffset);
      Assert.Equal(0x85, Assert.IsType<OriginOpjuParser.TLVRecord>(records.Single(record => record.Offset == 0x32AD)).Tag);
    }

    [Fact]
    public void ImplicitLengthTagsBeforeFollowingRecordsAreFramedInFunctionFixture()
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfWindows", "OneEmptyWorksheet_OneFunction.opju");
      byte[] data = File.ReadAllBytes(path);
      var records = new OriginOpjuParser().ParseIntoRecords(data);

      foreach (int offset in new[] { 0x28D8, 0x32CB, 0x344D })
      {
        var record = Assert.IsType<OriginOpjuParser.ImplicitLengthTLVRecord>(records.Single(record => record.Offset == offset));
        Assert.Equal(data[offset], record.Tag);
        Assert.Equal(0, record.Payload.Length);
        Assert.Equal(offset + 1, record.NextOffset);
      }
    }

    [Fact]
    public void TopLevelTag80RecordsAreAuditedForParentCandidates()
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfWindows", "OneEmptyWorksheet_OneGraph.opju");
      byte[] data = File.ReadAllBytes(path);
      var parser = new OriginOpjuParser();
      var records = parser.ParseIntoRecords(data);

      var parentOffsets = new HashSet<int>(records
        .OfType<OriginOpjuParser.ParentRecord>()
        .Select(parent => parent.Offset));
      var nestedOffsets = new HashSet<int>(records
        .OfType<OriginOpjuParser.ParentRecord>()
        .SelectMany(parent => parent.Children.Select(child => child.Offset)));
      var topLevelOffsets = new HashSet<int>(records.Select(record => record.Offset));

      var candidates = Enumerable.Range(0, data.Length - 1)
        .Where(offset => data[offset] == 0x80 && topLevelOffsets.Contains(offset) &&
                         !parentOffsets.Contains(offset) && !nestedOffsets.Contains(offset))
        .Where(offset => parser.IsValidParentTLVRecord(data, offset, data.Length - offset))
        .Select(offset => offset.ToString("X8"))
        .ToList();

      Assert.Empty(candidates);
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

    [Theory]
    [InlineData("OneEmptyWorksheet_OneFunction.opju", 0x2B20, new byte[] { 0xEA, 0x02, 0x01, 0x58 })]
    [InlineData("OneEmptyWorksheet_OneFunction.opju", 0x2D66, new byte[] { 0xEA, 0x02, 0x01, 0x58 })]
    [InlineData("OneEmptyWorksheet_OneFunction.opju", 0x2F9E, new byte[] { 0xEA, 0x02, 0x01, 0x58 })]
    [InlineData("OneEmptyWorksheet_OneFunction.opju", 0x31B9, new byte[] { 0x8C, 0x03, 0x01, 0x58 })]
    [InlineData("OneEmptyWorksheet_OneGraph.opju", 0x292A, new byte[] { 0x9B, 0x04, 0x01, 0x58 })]
    [InlineData("OneGraph.opju", 0x0771, new byte[] { 0x9B, 0x04, 0x01, 0x58 })]
    public void FourBytePatternsBehindAnchorsAreFramed(string fileName, int offset, byte[] expected)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfWindows", fileName);
      byte[] data = File.ReadAllBytes(path);
      var records = new OriginOpjuParser().ParseIntoRecords(data);

      var record = Assert.IsType<OriginOpjuParser.FourBytePatternRecord>(records.Single(r => r.Offset == offset));
      Assert.Equal(expected, record.Payload.ToArray());
      Assert.Equal(offset + 4, record.NextOffset);
    }

    [Fact]
    public void FourBytePatternWithoutAnchorRemainsUnknown()
    {
      byte[] data = { 0xEA, 0x02, 0x01, 0x58, 0x80, 0x09, 0x98, 0x03, 0x40, 0xB3 };
      var parser = new OriginOpjuParser();

      parser.FillUpUnknownRegion(data, 0, data.Length);

      Assert.DoesNotContain(parser.Records, record => record is OriginOpjuParser.FourBytePatternRecord);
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
