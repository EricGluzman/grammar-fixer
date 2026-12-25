using GrammarFixer.Core;
using Xunit;

public class ChangeTrackerTests
{
    static string[] Up(ChangeTracker t, string text, bool whole = true) => t.Update(text, whole).Select(s => s.Text).ToArray();

    [Fact] public void Text_that_was_already_there_is_never_returned()
    {
        var t = new ChangeTracker();
        Assert.Empty(Up(t, "Old one. Old two."));
        Assert.Empty(Up(t, "Old one. Old two."));
    }
    [Fact] public void Typed_sentence_is_returned_and_neighbours_are_not()
    {
        var t = new ChangeTracker();
        Up(t, "Old one. Old two.");
        Assert.Equal(new[] { "New her." }, Up(t, "Old one. New her. Old two."));
    }
    [Fact] public void Typing_from_empty_works_letter_by_letter()
    {
        var t = new ChangeTracker();
        Up(t, "");
        string[] last = [];
        const string full = "He go home. She dont.";
        for (int i = 1; i <= full.Length; i++) last = Up(t, full[..i]);
        Assert.Equal(new[] { "He go home.", "She dont." }, last);
    }
    [Fact] public void Deleting_a_letter_touches_that_sentence()
    {
        var t = new ChangeTracker();
        Up(t, "Cats run. Dogs bark.");
        Assert.Equal(new[] { "Cats ru." }, Up(t, "Cats ru. Dogs bark."));
    }
    [Fact] public void Loading_another_document_into_the_same_box_is_not_typing()
    {
        var t = new ChangeTracker();
        Up(t, "short note");
        Assert.Empty(Up(t, string.Concat(Enumerable.Repeat("Private line here. ", 20))));
        var t2 = new ChangeTracker();
        Up(t2, "");
        Assert.Empty(Up(t2, string.Concat(Enumerable.Repeat("Private line here. ", 200))));
    }
    [Fact] public void Coming_back_keeps_marks_but_does_not_add_text_that_changed_meanwhile()
    {
        var t = new ChangeTracker();
        Up(t, ""); Up(t, "I has it.");
        t.Rebase("I has it. Someone else wrote this.");
        Assert.Equal(new[] { "I has it." }, Up(t, "I has it. Someone else wrote this."));
    }
    [Fact] public void Moving_through_a_large_document_checks_nothing_but_typing_there_does()
    {
        var t = new ChangeTracker();
        Up(t, "Para one text. Para two text.", false);
        Assert.Empty(Up(t, "Completely different part. Of the big file.", false));
        Assert.Equal(new[] { "Completely differents part." }, Up(t, "Completely differents part. Of the big file.", false));
    }
}
