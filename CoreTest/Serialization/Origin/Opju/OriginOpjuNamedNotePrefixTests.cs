using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  public class OriginOpjuNamedNotePrefixTests
  {
    private static readonly byte[] Header = [0, 0x0A, 0, 0, 0, 0, 0x0A, 0];

    [Theory]
    [InlineData("ERR", "findex")]
    [InlineData("IMGEXP", "AXISTYPE", "ERR")]
    [InlineData("IFILE", "JJ", "II", "ERR", "IMGEXP", "PAGE_NOCLICK")]
    public void NamedEntriesBeforeHeaderArePreserved(params string[] names)
    {
      var original = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "OneWorksheet.opju"));
      var records = new OriginOpjuParser().ParseIntoRecords(original);
      var header = Assert.Single(records.OfType<OriginOpjuParser.NoteSectionHeaderRecord>());
      var pointer = Assert.Single(records.OfType<OriginOpjuParser.ImageTableOffsetRecord>());
      var entries = names.SelectMany((name, i) => Entry(name, i == 0 ? new byte[8] : new byte[] { 0x0A, 0, 0, 0, 0, 0, 0xF0, 0x3F })).ToArray();
      var bytes = original.ToList();
      bytes.InsertRange(header.Offset, entries);
      var data = bytes.ToArray();
      BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(pointer.Offset, 8), BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(pointer.Offset, 8)) + entries.Length);
      var parsed = new OriginOpjuParser().ParseIntoRecords(data);
      Assert.Equal(header.Offset + entries.Length, Assert.Single(parsed.OfType<OriginOpjuParser.NoteSectionHeaderRecord>()).Offset);
      Assert.Equal(entries, Assert.IsType<OriginOpjuParser.UnknownRegionRecord>(parsed.Single(r => r.Offset == header.Offset)).Payload.ToArray());
      Assert.Single(parsed.OfType<OriginOpjuParser.ResultsLogRecord>());
    }



    private static byte[] Entry(string name, byte[] value) => System.Text.Encoding.ASCII.GetBytes(name).Concat(new byte[] { 0x0A }).Concat(value).Concat(new byte[] { 0x0A }).ToArray();
  }
}
