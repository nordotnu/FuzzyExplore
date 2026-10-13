# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this directory.

`Algo.cs` is a port of fzf's `src/algo/algo.go` (MIT license; the notice is in `THIRD-PARTY-NOTICES.txt` and is
embedded in the app). `Pattern.cs` is fzf's extended search syntax. The goal is **the same results in the same order
as `fzf --filter --scheme=path`**, so a change that alters ranking is a regression unless it's meant to diverge from fzf.

## Behavior that matches fzf on purpose

- **"path" scheme:** the only delimiters are `\` and `/`, the initial character class is `Delimiter`,
  `BonusBoundaryWhite = 8` and `BonusBoundaryDelimiter = 9`. This is the scheme fzf uses with its built-in file walker.
- **Backward matching.** fzf's `pathname` tiebreak sets `forward = false`, so among equally good alignments the
  **rightmost** wins (the one closest to the file name). That's why:
  - the score comparisons are `>=`
  - `ExactMatch` scans occurrences right to left
  - `FuzzyMatchV1` scans backward
  - the `M == 1` fast path takes the rightmost occurrence with the highest bonus
- **Exact start offset.** `FuzzyMatchV2` always backtraces, even without highlight positions, because the pathname
  tiebreak in `SearchEngine.Scan` needs the true start (`minBegin`). Cells left of `F[i+1]` in the next row are never
  written during a call; the backtrace treats them as 0. fzf reads stale memory there, which is the only known source
  of ordering differences, and only among near-ties deep in long result lists.
- **Ranking key** (in `SearchEngine.MakeRank`): score descending, then pathname tiebreak (distance from the last `\`,
  or 0xFFF when the match starts in the directory part), then length, then walk order.
- **Smart case** is decided per term. Inverse (`!`) terms add no score and no highlight positions.

## Invariants the engine relies on

- `Pattern.IsRefinement(prev, next)` must only return true when every match of `next` is also a match of `prev`.
  The engine then searches only the previous matches, so a wrong `true` silently drops results. Keep it conservative.
- `CharMask` is a "must contain these characters" prefilter. It has to fold case exactly like `Algo.Fold`, or it
  rejects real matches. `Pattern.RequiredMask` only includes single-term, non-inverse sets.
- Matching must not allocate. All buffers live in `MatchScratch`: one per thread (`[ThreadStatic]` in the engine),
  plus one per `ResultsView` for highlights. The hot loops in `FuzzyMatchV2` use pointers on purpose, to avoid array
  bounds checks; keep the offsets in sync with the managed-array version of the algorithm.

## Verifying a change

```powershell
.\build.ps1
Get-ChildItem "C:\Program Files\dotnet" -Recurse -Name | Out-File -Encoding ascii $env:TEMP\list.txt   # no BOM
dist\FuzzyExplore.exe --rank $env:TEMP\list.txt "msbuild targets" $env:TEMP\ours.txt                  # "score<TAB>tie<TAB>path"
Get-Content $env:TEMP\list.txt | fzf --filter="msbuild targets" --scheme=path > $env:TEMP\fzf.txt
```

Compare the path column of `ours.txt` with `fzf.txt` line by line, over a range of queries (fuzzy, `'exact`, `^prefix`,
`.cs$`, `!negation`, `a | b`, uppercase, single characters). Before this file was written, 19 of 22 queries over 32k
paths produced identical full rankings; the rest differed only in deep-tail ties.

Performance: `dist\FuzzyExplore.exe --bench <folder> <out.txt> [queries]` and `--micro <folder> <out.txt> <query>`.
`C:\Windows` (about 378k entries, long WinSxS paths) is the stress case: about 20 to 40 ms per keystroke on 12 cores.
Run the published build (ReadyToRun); a plain `dotnet build` starts on unoptimized JIT code.
