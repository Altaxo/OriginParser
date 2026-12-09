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
      Assert.Contains("Content=00000004..00000083", writer.ToString());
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
