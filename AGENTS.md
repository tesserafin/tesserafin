# Rules for agents

**No legacy to maintain.** Breaking changes are allowed: the server, the API, the SDK and the clients move together. Go
for the target architecture and delete the paths that it makes useless: no detection of an old server, no double
behaviour, no layer of coexistence. One exception, the data of the users: a database from 0.3.0 or later must still open,
through a migration.

[CONTRIBUTING.md](CONTRIBUTING.md) applies to you as to everybody.

| Need | Where |
| --- | --- |
| The map of the code, and the direction of the dependencies | [ARCHITECTURE.md](ARCHITECTURE.md) |
| Build, test, format | [BUILDING.md](BUILDING.md) |
| The API contract | `bash ci/openapi-generate.sh`, then [openapi-contract.md](docs/openapi-contract.md) |
| A real server with a small library | `bash ci/serve-e2e.sh --exec '<command>'`, then [e2e-real-server.md](docs/e2e-real-server.md) |

## Invariants

- The decision to play a file reads no file, no database and no request.
- Each write to the library has one owner, and entities hold no static service.
- No password, key or token in a log or in an error message.
- The key of a provider is never written in the code or in a test.
- Dates are UTC in the database and in the API.

## Done means

1. `dotnet build Tesserafin.sln` without a warning, and the tests of what you touched pass.
2. `dotnet format Tesserafin.sln --verify-no-changes` on the **whole** solution: it finds what the build does not.
3. A test fails without the change.
4. The documentation and `CHANGELOG.md` say what changed for the users.
5. What was not tried is written in the pull request.
