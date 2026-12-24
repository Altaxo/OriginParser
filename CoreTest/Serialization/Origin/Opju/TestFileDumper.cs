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
using System.Linq;
using System.Text;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
  /// <summary>Tests and utilities for writing diagnostic dumps of OPJU fixtures.</summary>
  public class TestFileDumper
  {
    /// <summary>Parses each OPJU fixture and writes a record dump beside it.</summary>
    [Fact]
    public void DumpTestFilesWithOriginOpjuRecordParser()
    {
      var path = AppDomain.CurrentDomain.BaseDirectory;

      // Search each of the parent directories to find the directory containing a csproj file, which is assumed to be the root of the project.
      while (path != null && !Directory.GetFiles(path, "*.csproj").Any())
      {
        path = Directory.GetParent(path)?.FullName;
      }

      path = Path.Combine(path, "Serialization", "Origin", "TestFiles");

      var dir = new DirectoryInfo(path);
      var files = dir.GetFiles("*.opju", SearchOption.AllDirectories);

      var failedFiles = new StringBuilder();

      foreach (var file in files)
      {
        try
        {

          using var stream = file.OpenRead();
          var parser = new OriginOpjuParser();
          parser.ParseIntoRecords(stream);
          var dumpPath = Path.Combine(file.DirectoryName, Path.GetFileNameWithoutExtension(file.Name) + ".dump");

          using (var fileWriter = new StreamWriter(dumpPath, false, Encoding.UTF8))
          {
            foreach (var record in parser.Records)
            {
              record.Dump(fileWriter);
            }
          }

          var descriptionPath = Path.Combine(file.DirectoryName, Path.GetFileNameWithoutExtension(file.Name) + ".txt");
          Assert.True(File.Exists(descriptionPath), $"Description file '{descriptionPath}' does not exist.");
        }
        catch (Exception ex)
        {
          failedFiles.AppendLine($"Error processing file '{file.FullName}': {ex.Message}");
        }
      }
      if (failedFiles.Length > 0)
      {
        throw new Exception($"The following files failed to process:\n{failedFiles}");
      }
    }

    /// <summary>Writes a record dump for one named OPJU fixture.</summary>
    [Theory]
    [InlineData(@"SysVariations\NumberOfWindows\OneEmptyWorksheet_OneFigure.opju")]
    public void DumpOneTestFilesWithOriginOpjuRecordParser(string partialName)
    {
      var path = AppDomain.CurrentDomain.BaseDirectory;

      // Search each of the parent directories to find the directory containing a csproj file, which is assumed to be the root of the project.
      while (path != null && !Directory.GetFiles(path, "*.csproj").Any())
      {
        path = Directory.GetParent(path)?.FullName;
      }

      var fileName = Path.Combine(path, "Serialization", "Origin", "TestFiles", "4.3683", partialName);

      var file = new FileInfo(fileName);


      var parser = new OriginOpjuParser();
      var data = File.ReadAllBytes(file.FullName);


      try
      {
        parser.ParseIntoRecords(data);
      }
      /*
      catch (Exception ex)
      {
        throw new Exception($"Error processing file '{file.FullName}': {ex.Message}");
      }
      */
      finally
      {
        var bytes = File.ReadAllBytes(file.FullName);
        parser.FillUpWithUnknownRegionRecords(bytes);

        var dumpPath = Path.Combine(file.DirectoryName, Path.GetFileNameWithoutExtension(file.Name) + ".dump");

        using var fileWriter = new StreamWriter(dumpPath, false, Encoding.UTF8);

        foreach (var record in parser.Records)
        {
          record.Dump(fileWriter);
        }
      }
    }
  }
}
