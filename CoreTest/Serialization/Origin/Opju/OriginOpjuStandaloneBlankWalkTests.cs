using System;
using System.IO;
using System.Reflection;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  public class OriginOpjuStandaloneBlankWalkTests
  {
    [Fact]
    public void StandaloneBlankIsWalkedAndStillRequiresTerminator()
    {
      var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(OriginOpjuParser.ValueBlockItemType.TextNumeric, 0x21, 0x61, 10, false);
      var walk = typeof(OriginOpjuParser).GetMethod("WalkValueBlockItems", BindingFlags.Static | BindingFlags.NonPublic)!
          .CreateDelegate<Func<byte[], int, uint, OriginOpjuParser.ValueBlockItemDescriptor, int, bool, int>>();
      byte[] block = [0x0A, 5, 2, 0, 0, 0x65, 0, 0, 0x64, 0xCE, 0xFA];
      Assert.Equal(block.Length, walk(block, 3, 2, descriptor, 0, true));
      Assert.Throws<InvalidDataException>(() => walk(block[..^1], 3, 2, descriptor, 0, true));
      Assert.Throws<InvalidDataException>(() => walk(block[..5], 3, 2, descriptor, 0, true));
    }
  }
}
