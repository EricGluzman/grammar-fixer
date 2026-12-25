# Grammar Fixer: design (approved 2026-12-25)

## Intent
Type in almost any Windows app in English, Russian, Hebrew or French; grammar mistakes are
marked in place and nothing changes until the user double-clicks a mark, which fixes that mistake.

## Decided by the user
- Languages: English, Russian, Hebrew, French.
- Mark only (underline + light highlight); double-click on the mark applies the fix.
- English, Russian and French are checked on the PC. Only Hebrew is checked with online AI.
- No checking while playing games.
- Everything else as proposed in the conversation (below).

## Behaviour
- Runs from an icon near the clock; starts with Windows; can be paused or turned off per app.
- About a second after typing stops, the sentences the user changed are checked. Language is
  detected per sentence. Text that was already there (opened documents) is not checked.
- Red underline and light highlight, including right-to-left. Hover shows the suggested fix.
- Double-click on a mark replaces only that part, as typed input, so Ctrl+Z works where the app
  supports it. Double-click elsewhere is untouched.
- Grammar, spelling and punctuation only. Never style or wording.
- Never reads password fields. Password managers and banking are off by default. No text is saved
  to disk. Only Hebrew sentences ever leave the PC.

## Non-goals
Rewriting, translation, tone suggestions, games, apps that hide their text from Windows.

## Failure would be
Changing text without a double-click; replacing the wrong text; sending non-Hebrew text online; sending anything when AI is off;
getting in the way of a game.

## Approaches
1. Everything online: best quality, all text leaves the PC. Rejected by the user.
2. Everything on the PC: private, but no good free Hebrew grammar checker. Rejected.
3. **Picked:** LanguageTool bundled and run locally for English/Russian/French, Claude for Hebrew
   with the user's own key.

## Builder's calls
- C# / .NET, Windows Forms. Text is read through Windows UI Automation (the screen-reader interface).
- Marks are drawn in a click-through window, so they never take focus.
- Games: paused for full-screen apps (except browsers and Office) and for programs in game-store folders.
- Banking in a browser is recognised from the window title.

## Added 2026-12-25: Hebrew without AI (asked for by the user)
- Settings offer "Without AI" and "With AI" for Hebrew. Without AI nothing is sent online.
- Without AI covers spelling (Hspell dictionary, fixes ranked by word frequency) and a few listed grammar
  mistakes: doubled small words, and "אני יעשה" for "אני אעשה". Other Hebrew grammar needs the AI.
- Unknown words with no likely fix are left unmarked, because they are usually names or slang.
- Until the user chooses, AI is used only if a key is already saved.

## Added 2026-12-25: fixes that fit the sentence (the user found the fixes inaccurate)
- Cause 1: LanguageTool guesses a fix from the letters of one word ("righ" became "high", "tet" became "Tet").
- Cause 2: a sentence with half its words misspelled was taken for a foreign language and got no marks.
- Now LanguageTool only says which words do not exist. SentenceSpeller picks the fixes for the whole sentence
  from word frequency, how likely the slip is and, in English, which words usually stand side by side.
- In English it also marks real words that do not fit ("to tri"), and u, r, pls, plz, thx.
- A sentence counts as foreign only if it stays unbelievable after correction.

## Added 2026-12-25: no wait after a fix (reported by the user)
- After a fix the other marks in the sentence stay, moved to their new places, and the sentence is checked
  again at once instead of after the usual typing pause.
- A short sentence without telling words is read as English or French by how believable it looks in each,
  and that choice is kept through fixes.
