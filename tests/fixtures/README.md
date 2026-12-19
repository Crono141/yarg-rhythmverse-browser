# Test fixtures

Saved Rhythmverse responses the parser and client tests read.

- `*.synthetic.*` were written by hand (2026-12-19) from the response shape in the handoff doc and the quirks YARGLE's
  client handles, because the cloud sandbox can't reach rhythmverse.co. They deliberately mix the field types the API
  is known to mix.
- `*.real.json` are real responses saved on 2026-12-19 (search, browse by downloads, an empty search, the dictionary, the filters list).
- More real responses join them: run the query tool with `--save`, for example
  `dotnet run --project tools/SongQuery -- search "Iron Maiden" --instrument drums --save tests/fixtures/search-iron-maiden-drums.real.json`,
  then add a test that reads the file. Real files are what the parser has to keep up with.
