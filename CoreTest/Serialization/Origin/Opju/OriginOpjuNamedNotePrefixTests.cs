using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Reflection;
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

    [Fact]
    public void MalformedTruncatedOrOverlongEntriesDoNotAdvance()
    {
      var entry = Entry("ERR", [0, 0, 0, 0, 0, 0, 0, 0]);
      var complete = entry.Concat(Entry("findex", [0, 0, 0, 0, 0, 0, 0xF0, 0x3F])).Concat(Header).ToArray();
      var find = typeof(OriginOpjuParser).GetMethod("FindNoteSectionPrefixEnd", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<byte[], int, int>>();
      Assert.Equal(complete.Length - Header.Length, find(complete, 0));
      for (int length = 0; length < complete.Length; ++length)
        Assert.Equal(0, find(complete.Take(length).ToArray(), 0));
      var missingDelimiter = complete.ToArray();
      missingDelimiter[entry.Length - 1] = 0;
      Assert.Equal(0, find(missingDelimiter, 0));
      var badName = complete.ToArray();
      badName[1] = 0x80;
      Assert.Equal(0, find(badName, 0));
      Assert.Equal(0, find(Entry(new string('A', 65), new byte[8]).Concat(Header).ToArray(), 0));
      Assert.Equal(0, find(Enumerable.Repeat(entry, 400).SelectMany(x => x).Concat(Header).ToArray(), 0));
    }

    private static byte[] Entry(string name, byte[] value) => System.Text.Encoding.ASCII.GetBytes(name).Concat(new byte[] { 0x0A }).Concat(value).Concat(new byte[] { 0x0A }).ToArray();
  }
}
