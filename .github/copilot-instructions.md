# Copilot Instructions

## Project Guidelines

* The OPJU parser is designed to split the .opju file into records. The splitting should be done by linearly parsing the records from the begin of the file to the end,  and to jump to the next record by extracting the length, either from the record itself, or from information contained in previous records. Scanning of the file for markers in order to extract the start of the next record is discouraged.
* For OPJU worksheet datasets, infer the book and sheet from names such as Book1\_A for sheet 1 and Book1\_A@2 for sheet 2; retain other unproven metadata as unresolved.
* The SysVariations test files folder contains systematic variations of one property per subfolder. Each subfolder contains a \_README.txt description of the variation, and various .opju test files. Each .opju test file comes with a corresponding .txt file containing the description, a corresponding .dump file containing the hex dump of the .opju file, already parsed into TLV records and binary blocks, and a .json file describing the content.
* After figuring out how to parse a property, update Findings.md with the new findings.
* When adding new code, please comment essential sections.
* When running into problems interpreting the records, always have a look at the parser code of the old .opj file format (OriginOpjParser.cs) for reference. Maybe the encoding is similar.
* After you changed the record parsing code, you can refresh the .dump files by running the test 'TestFileDumper.DumpTestFilesWithOriginOpjuRecordParser'.
* Do not run in circles. Focus.

