# ProtocolGen

Generates `shared/protocol-ts` from `WinFormsNT.Designer.Protocol`:

- `src/protocol.generated.ts`: the TypeScript contract types, enums, constants and method maps.
- `fixtures/messages/*.json`: one JSON message per method part, serialized by .NET from `Samples.cs`.
- `fixtures/frames/sample.bin` and `sample.json`: a binary frame and its field-by-field description.
- `test/fixtures.generated.ts`: the message fixtures as typed literals (`satisfies`), so `tsc` checks them against
  the generated types.

```bash
dotnet run --project tools/ProtocolGen             # write the files, then run tools/shared-hash.sh
dotnet run --project tools/ProtocolGen -- check    # fail when a committed file is out of date (CI)
```

The .NET tests (`tests/WinFormsNT.Designer.Protocol.Tests`) and the TypeScript tests (`shared/protocol-ts/test`) both
read the fixtures: that is the cross-language round-trip.
