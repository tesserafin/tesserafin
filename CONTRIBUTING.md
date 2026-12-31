# Contributing to Tesserafin

This guide is for the server. The browser client has [its own](https://github.com/tesserafin/tesserafin-web/blob/main/CONTRIBUTING.md).
The [code of conduct](CODE_OF_CONDUCT.md) applies to both, and gives the address to write to when something goes wrong.

## Before you write code

- **A bug:** [open an issue](https://github.com/tesserafin/tesserafin/issues) with the version and the steps, or send the
  correction straight away. For a vulnerability, follow [SECURITY.md](SECURITY.md) instead, and tell nobody else.
- **Something new:** open an issue first and wait for an answer. The [roadmap](https://github.com/tesserafin/tesserafin/issues/129)
  says what comes next, and [the ambition](docs/product-ambition.md) (in French) what the product is for. A new setting
  needs a reason: what is good for everybody is simply on.
- **A translation:** not now. The texts still change every week, so new ones are in English only.

[ARCHITECTURE.md](ARCHITECTURE.md) is the map of the code. [BUILDING.md](BUILDING.md) says how to build, test and format it.

## A pull request

1. **One subject.** A correction and a clean-up are two pull requests.
2. **The checks pass before anybody reviews it.** Build, tests and `dotnet format`, on your machine first.
3. **A test that fails without your change**, for a correction as for something new. If you could not write one, or
   could not try something, say so in the description: "not tried on a real television" is useful.
4. **English** for the code, the documentation and the discussion.
5. **`CHANGELOG.md`** says what users will notice, in their words. Nothing to notice, nothing to write.

`master` moves by fast-forward only, so rebase your branch instead of merging `master` into it.

## Tools that write code

You may use them, for the code and for the text. Say so in the pull request, under *Code assistance*. The three rules are
the same as for everybody: one subject, the checks pass first, and **you answer for every line**. If you cannot explain
a change, do not send it.

## What often surprises

- **No old path is kept.** A new way replaces the previous one, which is deleted, also in the API: the server and its
  clients move together. The data of the users are the exception: a database from 0.3.0 or later must still open.
- **The API contract is generated.** After a change of a route or of a model, run `bash ci/openapi-generate.sh` and commit
  both files of `openapi/`. The browser client then has to be generated from it: say so, a maintainer will help.
- **A warning is an error**, and so is a public member without documentation.

## Licence

The server is under [GPL-2.0-or-later](LICENSE), and what you send is too. You keep your copyright.
