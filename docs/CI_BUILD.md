# Continuous Integration — building the EXE on GitHub

Written for: whoever owns the repository.

The project was developed on macOS, where WPF cannot be compiled. GitHub's
`windows-latest` runners have the .NET SDK, so **CI is the first environment
that actually builds this code**. That makes it more than a convenience: it is
how `OPEN-001` and `OPEN-002` in the defect register get closed.

## What the workflow does

`.github/workflows/build.yml`, three jobs:

| Job | Runner | What it proves |
|---|---|---|
| `accounting-rules` | ubuntu | The posting rules still satisfy every section 26 scenario. Seconds, no SDK needed, fails fast. |
| `build` | windows | Compiles the solution, runs the xUnit suite, publishes the self-contained EXE, lays out the pendrive folders, uploads both as artifacts. |
| `release` | ubuntu | On a `v*` tag, zips the pendrive package and attaches it to a GitHub Release. |

`build` runs only if `accounting-rules` passes. The publish step runs only if
the tests pass — section 30 forbids shipping a build whose accounting tests have
not passed, and the workflow enforces that rather than trusting discipline.

## Expect the first run to fail

Nothing here has ever been compiled. The first run will almost certainly stop at
the **Build** step with a list of C# errors. That is the point — the log is the
to-do list. Work through it, push again, repeat.

The reference suite (`accounting-rules`) should pass on the very first run,
because it has already been executed locally and passes 64/64. If that job ever
goes red, a posting rule has been broken and nothing else matters until it is
green again.

## Getting the EXE

- **Every push:** Actions → the run → *Artifacts* → `Accounting_USB_Pendrive`
  (the whole folder structure, ready to copy onto a drive) or
  `AccountingSoftware-exe` (just the executable). Kept 90 days.
- **Tagged releases:** `git tag v1.0.0 && git push origin v1.0.0` produces a
  Release with a downloadable zip.

Artifacts are zipped by GitHub, so the download is a zip of the folder — unzip
it onto the pendrive root.

## Cost

Windows runners bill at **2× minutes** on private repositories. A full build is
roughly 3–5 minutes, so about 6–10 billed minutes per push. The free tier gives
2,000 minutes a month, which is ample. Public repositories are free.

To keep usage down, the workflow only runs on `main`, `master`, `develop`, pull
requests and tags — not on every branch — and caches NuGet packages between runs.

## What CI still cannot do

Everything in `09_QA_Test_Plan.md` section 9.3 needs a human and real hardware:

- **T12** backup and restore
- **T13** pendrive protection — needs two physical drives
- **T15** USB removal during a save
- **T18** clean machine with no .NET and no network

A green CI badge means *it compiles and the accounting is right*. It does not
mean the product is releasable. `RELEASE_CHECKLIST.md` still governs that.

## Never commit

`.gitignore` already excludes these, but to be explicit — none of the following
belongs in the repository:

- `*.db` — live business data
- `database.keys` — the wrapped encryption keys
- `device.registration` — the pendrive binding
- `Backups/`, `Daily_Closing/`, `Logs/`, `Reports/`

These are produced on the pendrive at runtime. If a live pendrive is ever copied
into the working tree, check `git status` before committing.

**Use a private repository.** This is a client's accounting system.
