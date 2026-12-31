# Yapışkan Notlarda Otomatik Şifre Gizleme Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Automatically detect and visually mask passwords/secrets (`Password:`, `Şifre:`, `||secret||`, etc.) inside Sticky Note cards with per-secret reveal (15s auto-re-hide) and copy-without-reveal controls, while keeping search safe from leaking masked values.

**Architecture:** Extract pure line-level secret span parsing and search redaction into `Services/StickyNoteSecretParser.cs` (verified by a zero-dependency `net8.0` console test runner under `tests/OzelTarayici.Tests`), then wire interactive inline secret pills (`InlineUIContainer`) into `BuildNoteDocument` and search redaction into `FilterStickyNote` inside `MainWindow.xaml.cs`.

**Tech Stack:** C# 12, .NET 8 (`net8.0-windows`), WPF (`FlowDocument`, `RichTextBox`, `InlineUIContainer`, `DispatcherTimer`), `System.Text.RegularExpressions`.

**Spec:** [2026-12-31-sticky-note-password-masking-design.md](file:///c:/Users/bytun/Desktop/ilker/Projelerim/Ozel_Tarayici_Win/docs/superpowers/specs/2026-12-31-sticky-note-password-masking-design.md)

## Global Constraints

- Target framework is `net8.0-windows` (`OzelTarayici.csproj`); no new NuGet packages (offline environment).
- Sticky note persistence (`StickyNoteItem` / `SessionStorageService`) remains backward-compatible and unencrypted; edit modal (`EditNoteModalOverlay`) shows raw text; "Tüm Notu Kopyala" copies raw text.
- Code blocks (` ``` `) and inline backticks (`` `...` ``) must not have `||...||` or code lines corrupted by secret masking.
- Masked display uses fixed-length `••••••••` so password length is not leaked; revealed secrets auto-re-hide after 15 seconds.
- `FilterStickyNote` must not match inside masked secret values.

## Review Focus

- **Formatted label split across runs:** `**Şifre:** gizli123` where `Şifre:` is a bold `StickyNoteRun` and ` gizli123` is a plain run -> must detect `gizli123` by scanning the full line text rather than per-run text.
- **Logical OR inside inline code or fenced code:** `` `a || b || c` `` or a ` ``` ` block containing `password = "123"` -> must NOT be masked as a secret.
- **False positives & empty values:** `pasaport: 123` or `spin: 45` (partial word match) or `Şifre:   ` (no value) -> must NOT produce a secret pill.
- **Turkish casing:** `ŞİFRE: abc`, `şifrem = xyz`, `PAROLA: 999` -> must match case-insensitively regardless of current thread culture.
- **Search redaction:** Searching for `"gizli123"` in `NoteSearchBox` when a note contains `Şifre: gizli123` -> must NOT match; searching `"Şifre"` or the note title -> must match.

---

### Task 1: `StickyNoteSecretParser` and Offline Test Suite

**Files:**
- Modify: `OzelTarayici.csproj:1-34` (exclude `tests\**` from default SDK compile globs)
- Create: `Services/StickyNoteSecretParser.cs`
- Create: `tests/OzelTarayici.Tests/OzelTarayici.Tests.csproj`
- Create: `tests/OzelTarayici.Tests/Program.cs`

**Interfaces:**
- Produces:
  - `public readonly record struct NoteSecretSpan(int Start, int Length, string SecretValue);` in namespace `OzelTarayici.Services`
  - `public static class StickyNoteSecretParser` in namespace `OzelTarayici.Services` with:
    - `public static IReadOnlyList<NoteSecretSpan> FindSecretSpans(string line, IReadOnlyList<(int Start, int Length)>? protectedRanges = null)`
    - `public static string StripSecretsForSearch(string? text)`

- [ ] **Step 1: Exclude `tests\**` from `OzelTarayici.csproj` and scaffold `tests/OzelTarayici.Tests`**

Update `OzelTarayici.csproj` to add `<Compile Remove="tests\**" />` and `<None Remove="tests\**" />`, create `tests/OzelTarayici.Tests/OzelTarayici.Tests.csproj` targeting `net8.0` and compiling `../../Services/StickyNoteSecretParser.cs`, and write failing tests in `tests/OzelTarayici.Tests/Program.cs` covering:
- Keyword detection (`Password : abc123`, `şifre : 1234`, `ŞİFRE=xyz`, `Parola: p@ss w0rd`, `API Key: sk-123`)
- Inline `||secret||` detection (`Token ||abc|| ve ||def||`)
- Inline code protection (`` `a || b || c` `` yields 0 spans; ``Şifre: `abc` `` masks `abc` without crashing; `FindSecretSpans` respects `protectedRanges`)
- Boundary & empty guards (`pasaport: 123` -> 0 spans, `spin: 45` -> 0 spans, `Şifre:   ` -> 0 spans, `https://example.com` -> 0 spans)
- `StripSecretsForSearch` (`"Wifi\nŞifre: gizli123\n```\npassword: rawcode\n```"` removes `gizli123` while preserving `"Wifi"`, `"Şifre:"`, and fenced code block behavior; searching `"gizli123"` returns false on stripped text, searching `"Şifre"` returns true).

- [ ] **Step 2: Run tests to verify they fail before implementation**

Run: `dotnet run --project tests/OzelTarayici.Tests/OzelTarayici.Tests.csproj`
Expected: FAIL (missing `StickyNoteSecretParser` / `NoteSecretSpan`).

- [ ] **Step 3: Implement `Services/StickyNoteSecretParser.cs`**

Implement `NoteSecretSpan` and `StickyNoteSecretParser`:
- `KeywordRegex`: matches `(?<![\p{L}\p{N}_])(?:şifre(?:m|si|niz)?|sifre(?:m|si|niz)?|parola(?:m|sı|si|nız)?|password|passwd|pwd|pass|pin|secret|token|api[\s_-]*key|access[\s_-]*key|private[\s_-]*key)\s*[:=]\s*(.+)$` using `RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled` (checking both raw and Turkish-normalized lowercase or explicit character classes `[şs][iİı]fre` / `parola` so `ŞİFRE` works under any culture).
- `InlineSpoilerRegex`: matches `\|\|([^\r\n|]+?)\|\|` outside backtick spans `` `[^`\r\n]+` `` and caller-provided `protectedRanges` (for `StickyNoteRun.IsCode` segments).
- If a keyword match's value is wrapped in `||...||`, unwrap the `||` delimiters in `SecretValue` while spanning to the end of the trimmed value.
- `StripSecretsForSearch(string? text)`: walks lines, skips fenced ` ``` ` blocks, replaces each `NoteSecretSpan` on non-fenced lines with a single space, and returns the joined text.

- [ ] **Step 4: Run tests and app build to verify Task 1 passes**

Run: `dotnet run --project tests/OzelTarayici.Tests/OzelTarayici.Tests.csproj; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }; dotnet build OzelTarayici.csproj`
Expected: All assertions pass (`PASS`) and `OzelTarayici.csproj` builds with 0 errors.

- [ ] **Step 5: Commit Task 1**

```bash
git add OzelTarayici.csproj Services/StickyNoteSecretParser.cs tests/OzelTarayici.Tests
git commit -m "feat: add StickyNoteSecretParser with offline tests"
```

---

### Task 2: Interactive Secret Pill Rendering & Search Redaction in `MainWindow.xaml.cs`

**Files:**
- Modify: `MainWindow.xaml.cs:3267-3283` (`FilterStickyNote`)
- Modify: `MainWindow.xaml.cs:3781-4000` (`BuildNoteDocument` + new `CreateStickyNoteSecretInline` & run-slicing helper)

**Interfaces:**
- Consumes: `StickyNoteSecretParser.FindSecretSpans`, `StickyNoteSecretParser.StripSecretsForSearch`, `NoteSecretSpan` from Task 1.
- Produces:
  - `private InlineUIContainer CreateStickyNoteSecretInline(string secretValue, RichTextBox? hostRichTextBox)` in `MainWindow.xaml.cs`
  - `private void AppendNoteLineWithSecrets(...)` helper used by `BuildNoteDocument` when `enableInteractiveFeatures == true`

- [ ] **Step 1: Add unit test case for checklist + multi-run alignment in `tests/OzelTarayici.Tests/Program.cs`**

Add assertions verifying `FindSecretSpans` on lines with checklist prefixes stripped (`"Wifi Şifre: Abc!99"` after `"[ ] "` removal) and `||secret||` adjacent to `http://` URLs (`"https://site.com ||tok123||"` keeps URL intact and isolates `||tok123||`). Run `dotnet run --project tests/OzelTarayici.Tests/OzelTarayici.Tests.csproj` to confirm baseline passes.

- [ ] **Step 2: Implement `CreateStickyNoteSecretInline` in `MainWindow.xaml.cs`**

Create an `InlineUIContainer` (`BaselineAlignment = BaselineAlignment.Center`) hosting a compact pill `Border`:
- Displays `••••••••` in monospace (`NoteCodeFont`, `FontSize = 12`) when hidden, or `secretValue` when revealed.
- Includes `👁️` toggle button (`ToolTip = "Şifreyi Göster / Gizle"`) that toggles reveal state and starts/resets a 15-second `DispatcherTimer` to auto-re-hide; stops timers on `Unloaded`.
- Includes `📋` copy button (`ToolTip = "Şifreyi Panoya Kopyala"`) that calls `Clipboard.SetText(secretValue)` without revealing, briefly shows `✓` for 1.2 seconds (timer stopped on `Unloaded`).
- Respects `hostRichTextBox?.Foreground` (fallback `#1F2937`) and `hostRichTextBox.ActualWidth` (`SizeChanged` weak-ref pattern like `CreateStickyNoteCodeBlock`) so long revealed secrets wrap cleanly inside narrow cards.

- [ ] **Step 3: Wire `StickyNoteSecretParser.FindSecretSpans` into `BuildNoteDocument` (`MainWindow.xaml.cs`)**

In `BuildNoteDocument` step 4 (after handling `[ ] ` / `[x] ` checklist prefix):
- Build the plain text `linePlain` of the remaining `lineRuns` and compute `protectedRanges` from any `StickyNoteRun` with `IsCode == true`.
- Call `StickyNoteSecretParser.FindSecretSpans(linePlain, protectedRanges)`.
- If no secret spans are found, run the existing run loop unchanged; otherwise walk `[0..linePlain.Length]` slicing `lineRuns` cleanly across secret boundaries:
  - Non-secret slices preserve original `StickyNoteRun` formatting (`IsBold`, `IsItalic`, `IsUnderline`, `IsHighlight`, `IsCode`), inline `` `kod` ``, and `AppendTextWithLinks`.
  - Secret slices emit `CreateStickyNoteSecretInline(span.SecretValue, hostRichTextBox)` once per span.

- [ ] **Step 4: Redact secret values in `FilterStickyNote` (`MainWindow.xaml.cs:3267-3283`)**

Replace `!(note.Text ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)` with `!StickyNoteSecretParser.StripSecretsForSearch(note.Text).Contains(query, StringComparison.OrdinalIgnoreCase)` (while still checking `note.Title`).

- [ ] **Step 5: Build and run full verification**

Run:
```powershell
dotnet run --project tests/OzelTarayici.Tests/OzelTarayici.Tests.csproj; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }; dotnet build OzelTarayici.csproj -c Release
```
Expected: All unit tests pass and Release build succeeds with 0 errors.

- [ ] **Step 6: Commit Task 2**

```bash
git add MainWindow.xaml.cs tests/OzelTarayici.Tests/Program.cs
git commit -m "feat: mask sticky note passwords with inline reveal and copy"
```
