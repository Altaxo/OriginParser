using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  public class OriginOpjuB5NoteNameTests
  {
    [Fact]
    public void B5NameTagRetainsNoteAndItsBoundaries()
    {
      var data = ReadFixture();
      var before = new OriginOpjuParser().ParseIntoRecords(data);
      var note = Assert.Single(before.OfType<OriginOpjuParser.NoteRecord>());
      int nameTag = note.Offset + 1 + data[note.Offset + 1];
      data[nameTag] = 0xB5;
      var parser = new OriginOpjuParser();
      var records = parser.ParseIntoRecords(data);
      var parsed = Assert.Single(records.OfType<OriginOpjuParser.NoteRecord>());
      Assert.Equal(note.Offset, parsed.Offset);
      Assert.Equal(note.NextOffset, parsed.NextOffset);
      Assert.Equal(note.Name, parsed.Name);
      Assert.Equal(note.Text, parsed.Text);
      Assert.Equal(0xB5, parsed.Payload.Span[nameTag - parsed.Offset]);
      Assert.Single(records.OfType<OriginOpjuParser.ResultsLogRecord>());
    }

    [Theory]
    [InlineData(0xB4)]
    [InlineData(0xB6)]
    public void OtherNameTagsRemainRejected(byte tag)
    {
      var data = ReadFixture();
      var note = Assert.Single(new OriginOpjuParser().ParseIntoRecords(data).OfType<OriginOpjuParser.NoteRecord>());
      data[note.Offset + 1 + data[note.Offset + 1]] = tag;
      Assert.Contains("name record", Assert.Throws<InvalidDataException>(() => new OriginOpjuParser().ParseIntoRecords(data)).Message);
    }

    private static byte[] ReadFixture() => File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfWindows", "OneNote.opju"));
  }
}
