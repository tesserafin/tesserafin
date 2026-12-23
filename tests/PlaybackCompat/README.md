# Playback decision fixtures

Each file in `fixtures/` is one playback request (`input`) and the decision the engine
must make for it (`expected`). `tests/Tesserafin.Playback.Engine.Tests` runs them all:

- `FixtureSchemaValidationTests` checks every file against `schema/fixture.schema.json`;
- `FixtureParityTests` runs the engine on the input and compares its decision.

## Adding a fixture

1. Copy a file in `fixtures/` and name it `<what it covers>.json`. `id` is the file name
   without its extension.
2. Fill `input` with the domain objects (`ClientCapabilities`, `MediaSourceSnapshot`,
   `PlaybackConstraints`). No file paths, no secrets.
3. Fill `expected` with the decision, and say why in `description`. Let the case exceed one
   limit only, so that `expected.reasonCodes` is exactly what that limit produces.
4. Run the project's tests. A new `category` has to be added both to the schema and to
   `FixtureParityTests`.
