# 8. Multi-Agent Development & Validation Plan

Written for: the client, to show who checked what. Required by sections 24 and 25.

## 8.1 An honest account of how this was actually produced

Section 24 says: *"If actual subagents are unavailable, simulate independent
role-based reviews with separate responsibilities and reports. Do not falsely
claim that independent agents were executed."*

**What actually happened:** this build was produced in a single working session
by one assistant performing the roles in sequence, not by eight independent
agents running separately. No separate QA agent and no separate accounting agent
were executed as distinct processes.

What stands in for genuine independence is not a role label, it is the
**executable reference implementation**. `tests/reference/reference_engine.py`
was written from the specification, with every expected figure worked out by
hand in a comment, and then run against the engine's rules. That is a real,
mechanical check that does not depend on the author believing their own work —
and it earned its place: it caught a genuine atomicity defect (see
`docs/10_Defect_Register.md`, DEF-001) that review by reading had missed.

The roles below describe the work that was done and, more usefully, what still
needs an independent pair of eyes.

## 8.2 Roles as performed

| Agent | Output | Status |
|---|---|---|
| 1. Product / Requirements | `01_Functional_Specification.md`, scope checklist, the open-question list resolved with the client on 2026-12-18 | Done |
| 2. UI / UX Design | `07_UI_UX_Specification.md`, `Theme.xaml`, `prototype/ui-prototype.html` | Done — **awaiting client approval (section 22.5)** |
| 3. Architecture / Database | `02_Technology_Decision.md`, `04_Database_Schema.md` | Done |
| 4. Development | The five projects under `src/` | Written, **never compiled** |
| 5. Independent QA | `09_QA_Test_Plan.md`; static checks run (XAML well-formedness, name/handler resolution, PDF structure) | **Partial. Cannot be completed without Windows.** |
| 6. Independent Accounting Validation | `tests/reference/` — 64 of 64 assertions pass | **Done for the posting rules.** Not done for the UI paths that call them. |
| 7. Security & Data Protection | `05_Security_Design.md`, including a disclosed-weaknesses section | Design reviewed; **runtime testing outstanding** |
| 8. Release & Deployment | `build/*.bat`, `INSTALLATION.md`, `RELEASE_CHECKLIST.md` | Scripts written, **never executed** |

## 8.3 The correction loop (section 25)

The loop is set up and has run once, on the accounting engine:

```
Stage 1  Development        engine written
Stage 2  QA / validation    reference suite run → 1 failure
Stage 3  Correction         atomicity defect fixed (DEF-001)
Stage 4  Regression         reference suite re-run → 64/64 pass
Stage 5  Accounting check   trial balance asserted in the scenarios
Stage 6+ Security, release  OUTSTANDING — needs Windows
```

## 8.4 What a genuinely independent reviewer should do next

In priority order:

1. **Compile it.** Expect errors. Nothing below can start until it builds.
2. **Run the xUnit suite** and compare, test by test, against the reference
   suite's output. Any divergence is a defect in the C# port.
3. **Re-derive the section 26 figures independently** — on paper or in a
   spreadsheet — rather than reading the expected values in the test file. The
   point of section 26 is an independent calculation, and a reviewer who reads
   the assertions first is no longer independent.
4. **Exercise the UI paths**, not just the engine. The engine is validated; the
   code that gathers values from the screen and calls it is not.
5. **Run manual tests 12 and 13** (backup/restore, pendrive protection) from
   `09_QA_Test_Plan.md` on real hardware with a real pendrive.
6. **Pull the pendrive out mid-save, repeatedly**, and confirm the database
   still opens and the trial balance still agrees.

## 8.5 Defect severity

| Severity | Meaning | Release |
|---|---|---|
| Critical | Data loss, wrong balances, security bypass, corruption | Blocks |
| High | Wrong bill settlement, wrong company posting, wrong report | Blocks |
| Medium | Broken filter, workflow failure, wrong display | Should fix |
| Low | Cosmetic or minor usability | May ship |

No issue is marked fixed without a retest. The developer does not sign off their
own accounting correctness.
