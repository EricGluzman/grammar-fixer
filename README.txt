GRAMMAR FIXER

START
1. Unzip the whole folder somewhere permanent, for example Documents.
2. Open GrammarFixer.exe. Windows may say it does not know the program,
   because it is not signed: choose "More info", then "Run anyway".
3. The settings window opens once. Choose how Hebrew is checked, then Save.

HEBREW: WITH OR WITHOUT AI
Without AI: checked on this PC. Finds spelling mistakes and a few common grammar
mistakes. It cannot see most grammar mistakes, such as a wrong gender, and it
sometimes takes a foreign name for a spelling mistake.
With AI: finds those too. Needs a Claude API key; press "Test Hebrew" to try it.
You can switch at any time in Settings.

USE
Write in any app. About a second after you stop, mistakes get a red underline.
Point at one to see the fix. Double-click it to apply the fix. Ctrl+Z undoes it.
Only text you write or change is checked, not text that was already there.

The blue icon near the clock has: Pause, Turn off in this app, Settings, Exit.

WHERE YOUR TEXT GOES
English, Russian and French: checked on this PC.
Hebrew without AI: checked on this PC.
Hebrew with AI: the sentence is sent to Claude (Anthropic). A mainly Hebrew
sentence is sent whole, including any words in other languages.
Your text is never saved to disk by this program. Password fields are not read.

IT STAYS OFF
In games, full-screen programs (except browsers and Office), banking pages,
password managers, code editors and terminals. Banking pages are recognised by
the window title, so a bank whose title does not say so can be missed: use
"Turn off in this app" or "Pause" there.

IF THERE ARE NO UNDERLINES IN AN APP
Some apps hide their text from Windows. Programs run "as administrator" do too.

REMOVE
Untick "Start with Windows" in Settings, choose Exit, delete the folder and
%APPDATA%\GrammarFixer.

INCLUDES
LanguageTool 6.8 (LGPL 2.1, languagetool.org) and OpenJDK 21 (GPL 2 with
Classpath Exception, see engine\java\legal). Hebrew word lists: Hspell (AGPL 3)
and wordfreq (CC BY-SA 4.0), see engine\hebrew\LICENSE.txt. Other word lists:
wordfreq (CC BY-SA 4.0) and SymSpell (MIT), see engine\words\LICENSE.txt.
Source code: https://github.com/EricGluzman/grammar-fixer
