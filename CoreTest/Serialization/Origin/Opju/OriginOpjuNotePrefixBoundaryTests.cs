using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  public class OriginOpjuNotePrefixBoundaryTests
  {
    [Fact]
    public void TruncatedPrefixAndMissingOrInvalidHeaderAreRejectedWithoutAddingRecords()
    {
      byte[] prefix = [0x76, 0x76, 0x0A, 0, 0, 0, 0, 0, 0, 0, 0, 0x0A];
      byte[] header = [0, 0x0A, 0, 0, 0, 0, 0x0A, 0];
      var invalidHeader = prefix.Concat(header).ToArray();
      invalidHeader[^1] = 1;
      foreach (var data in Enumerable.Range(0, prefix.Length + header.Length)
          .Select(length => prefix.Concat(header).Take(length).ToArray()).Append(invalidHeader))
      {
        var parser = new OriginOpjuParser();
        var read = typeof(OriginOpjuParser).GetMethod("ReadNoteOrFolderSection", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Action<byte[], int>>(parser);
        Assert.Throws<InvalidDataException>(() => read(data, 0));
        Assert.Empty(parser.Records);
      }
    }
  }
}
