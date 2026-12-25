# Grammar Fixer Implementation Plan

> Executed natively in one session, task by task, test-first for the logic.

**Goal:** a Windows tray app that marks grammar mistakes in other apps and fixes one on double-click.
**Architecture:** `Core` (no Windows code, fully tested on Linux) holds sentences, language detection,
checkers, change tracking and app rules. `App` (Windows Forms) holds screen reading, marks, mouse and tray.
**Tech stack:** .NET 10, LanguageTool 6.8 on a private Java runtime, Anthropic C# SDK, Windows UI Automation.
**Spec:** `docs/design.md`

## Global constraints
- Only Hebrew sentences go online. English, Russian, French use 127.0.0.1 only.
- Text changes only on a double-click on a mark, and only if the text there is still what was checked.
- Never read password fields. Never write user text to disk or logs.
- Paused in games.

## Review focus
1. Text changed between check and double-click -> do nothing. (Task 4)
2. Opening an existing document -> not checked, not sent. (Task 2)
3. Mixed Hebrew/English sentence -> one language chosen, offsets right. (Task 1, 3)
4. Hebrew AI rewrites instead of correcting -> reply discarded. (Task 3)
5. No key, no internet or engine crash -> no marks, visible status, never a crash. (Task 3, 5)

## Tasks
- [x] 1. `Core/Sentences.cs`, `Core/LanguageDetector.cs`: `Sentences.Split(string) -> List<Sentence(Start, Text)>`;
      `LanguageDetector.Detect(string) -> Language {None, English, French, Russian, Hebrew, LatinUnsure}`.
- [x] 2. `Core/ChangeTracker.cs`: `Update(string text, bool wholeDocument) -> List<Sentence>` returns only sentences the user touched.
- [x] 3. `Core/LanguageToolChecker.cs`, `Core/HebrewChecker.cs`, `Core/WordDiff.cs`, `Core/GrammarService.cs`:
      `IChecker.CheckAsync(string sentence, ...) -> IReadOnlyList<Issue(Start, Length, Original, Replacement, Message)>`. Real engine used in tests.
- [x] 4. `App`: `TextReader` (UI Automation), `Overlay`, `MouseHook`, `Fixer`.
- [x] 5. `App`: `EngineProcess`, tray menu, settings, start with Windows; `Core/AppRules.cs` (games, passwords, banking).
- [x] 6. Package: engine + Java + app in one zip; run what can be run here; README.
