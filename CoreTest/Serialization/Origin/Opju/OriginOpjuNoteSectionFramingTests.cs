using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  public class OriginOpjuNoteSectionFramingTests
  {
    [Fact]
    public void AdditionalNoteSectionPrefixIsPreserved()
    {
      var original = ReadFixture();
      var records = new OriginOpjuParser().ParseIntoRecords(original);
      var header = Assert.Single(records.OfType<OriginOpjuParser.NoteSectionHeaderRecord>());
      var pointer = Assert.Single(records.OfType<OriginOpjuParser.ImageTableOffsetRecord>());
      byte[] extension = { 0x76, 0x76, 0x0A, 0, 0, 0, 0, 0, 0, 0, 0, 0x0A };
      var bytes = original.ToList();
      bytes.InsertRange(header.Offset, extension);
      var data = bytes.ToArray();
      long tableOffset = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(pointer.Offset, 8));
      BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(pointer.Offset, 8), tableOffset + extension.Length);

      var result = new OriginOpjuParser().ParseIntoRecords(data);
      var parsedHeader = Assert.Single(result.OfType<OriginOpjuParser.NoteSectionHeaderRecord>());
      Assert.Equal(header.Offset + extension.Length, parsedHeader.Offset);
      var prefix = Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(result.Single(r => r.Offset == header.Offset));
      Assert.Equal(extension, prefix.Payload.ToArray());
      Assert.Single(result.OfType<OriginOpjuParser.ResultsLogRecord>());
    }

    [Fact]
    public void InvalidAdditionalNoteSectionPrefixIsRejected()
    {
      var original = ReadFixture();
      var records = new OriginOpjuParser().ParseIntoRecords(original);
      var header = Assert.Single(records.OfType<OriginOpjuParser.NoteSectionHeaderRecord>());
      original[header.Offset] = 0x76;
      Assert.Throws<InvalidDataException>(() => new OriginOpjuParser().ParseIntoRecords(original));
    }

    [Theory]
    [InlineData(0x0A, true)]
    [InlineData(0x00, false)]
    public void CompressedResultsLogIsBoundedByItsOwnDelimiter(byte delimiter, bool valid)
    {
      var original = ReadFixture();
      var records = new OriginOpjuParser().ParseIntoRecords(original);
      var log = Assert.Single(records.OfType<OriginOpjuParser.ResultsLogRecord>());
      var tree = Assert.Single(records.OfType<OriginOpjuParser.ProjectTreeRecord>());
      var pointer = Assert.Single(records.OfType<OriginOpjuParser.ImageTableOffsetRecord>());
      byte[] compressedLog = [
        0x80, 0x16, 0x98, 0x01, 0x01, 0x81, 0x10,
        1, 2, 3, 4, 5, 6, 7, 8, 1, 2, 3, 4, 5, 6, 7, 8, 0xB5,
        0x0B, .. "ResultsLog\0\n"u8,
        0x0B, 0, 0, 0, 0x0A, 6, 0, 0, 0, 0x60, .. "Grün\0"u8, delimiter];
      var data = original[..log.Offset].Concat(compressedLog).Concat(original[(log.Offset + log.Payload.Length)..]).ToArray();
      int shift = compressedLog.Length - log.Payload.Length;
      var imageTableOffset = data.AsSpan(pointer.Offset, 8);
      BinaryPrimitives.WriteInt64LittleEndian(imageTableOffset, BinaryPrimitives.ReadInt64LittleEndian(imageTableOffset) + shift);

      if (!valid)
      {
        Assert.Throws<InvalidDataException>(() => new OriginOpjuParser().ParseIntoRecords(data));
        return;
      }

      var result = new OriginOpjuParser().ParseIntoRecords(data);
      var parsedLog = Assert.Single(result.OfType<OriginOpjuParser.ResultsLogRecord>());
      Assert.Equal("Grün", parsedLog.Text);
      Assert.Equal(compressedLog, parsedLog.Payload.ToArray());
      Assert.Equal(tree.Offset + shift, Assert.Single(result.OfType<OriginOpjuParser.ProjectTreeRecord>()).Offset);
    }

    static byte[] ReadFixture() => File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
        "Serialization", "Origin", "TestFiles", "4.3683", "OneWorksheet.opju"));
  }
}
