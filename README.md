# OriginParser

OriginParser is an extract from the Altaxo project (see https://github.com/Altaxo/Altaxo/tree/master/Altaxo/Core/Serialization/Origin). In Altaxo we have already a parser that parses the old-style Origin .opj project files in many different versions. But the new Origin versions don't support anymore the saving as .opj files. Instead, only the new .opju format is supported for save operations.

Because the format of the new .opju file is very different from the old .opj format, the aim of this project is to develop a parser that can parse .opju files. The goal is to parse the data, i.e. the data contained in worksheets and matrices.
What I will not strive for is to parse graphs.

Currently, the parser will be integrated back in the Altaxo project, where it serves for importing Origin project files.



# Licenses

The test files with systematic variation of the content (CoreTest/Serialization/Origin/SysVariations) may be useful for other projects as well. They contain the .opju files, a .txt file with the description, and for each folder a \_README.txt with the description of the variation.
They are released under the permissive CC BY-SA license with copyright (C) Dr. Dirk Lellinger 2026.



All other test files, and the code of this project is released under the [GPL-3](https://www.gnu.org/licenses/gpl-3.0.html) license, the same license used in [Altaxo](https://github.com/Altaxo/Altaxo).


# Development

If you run the TestFileDumper test, it will create for every .opju file in the TestFiles folder a corresponding .dump file, which is already structured by records. This helps manually inspecting the structure. See also the files OriginOpjuFileStructure.md and findings.md.

