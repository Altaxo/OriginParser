#region Copyright

/////////////////////////////////////////////////////////////////////////////
//    Altaxo:  a data processing and data plotting program
//    Copyright (C) 2002-2026 Dr. Dirk Lellinger
//
//    This program is free software; you can redistribute it and/or modify
//    it under the terms of the GNU General Public License as published by
//    the Free Software Foundation; either version 2 of the License, or
//    (at your option) any later version.
//
//    This program is distributed in the hope that it will be useful,
//    but WITHOUT ANY WARRANTY; without even the implied warranty of
//    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//    GNU General Public License for more details.
//
//    You should have received a copy of the GNU General Public License
//    along with this program; if not, write to the Free Software
//    Foundation, Inc., 675 Mass Ave, Cambridge, MA 02139, USA.
//
/////////////////////////////////////////////////////////////////////////////

#endregion Copyright

using System;
using System.IO;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju.SysVariations
{
  /// <summary>Tests parsing of project folder paths from OPJU fixtures.</summary>
  public class TestVariationsOfNumberOfFolders
  {
    /// <summary>Checks the ordered folder paths decoded from each fixture.</summary>
    [Theory]
    [InlineData("NoFolder.opju", new string[] { })]
    [InlineData("OneFolder.opju", new string[] { "Überlingen" })]
    [InlineData("TwoFolders.opju", new string[] { "München", "Überlingen" })]
    [InlineData("TwoFoldersOneSubfolder.opju", new string[] { "München", "München\\Äsund", "Überlingen" })]
    [InlineData("TwoFoldersTwoSubfoldersOneSubfolder.opju", new string[] { "München", "München\\Äsund", "München\\Äsund\\Öhren", "Überlingen", "Überlingen\\Ößburg" })]
    public void ExpectNumberOfFolders(string shortFileName, string[] expectedFolderNames)
    {
      var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683", "SysVariations", "NumberOfFolders", shortFileName);
      using var stream = File.OpenRead(path);
      var parser = new OriginOpjuParser(stream);
      Assert.Equal("4.3683", parser.FormatVersion);

      Assert.Empty(parser.Books);
      Assert.Empty(parser.Matrices);
      Assert.Empty(parser.Graphs);
      Assert.Empty(parser.Notes);

      Assert.Equal(expectedFolderNames.Length, parser.Folders.Count);

      for (int i = 0; i < expectedFolderNames.Length; i++)
      {
        Assert.True(parser.Folders.Contains(expectedFolderNames[i]), $"Folder '{expectedFolderNames[i]}' not found.");
      }

    }
  }
}
