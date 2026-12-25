using System.Net;
using System.Text;
using GrammarFixer.Core;
using Xunit;

/// Needs the real offline engine: ENGINE_URL, e.g. http://127.0.0.1:8099
public class CheckerTests
{
    static readonly string Url = Environment.GetEnvironmentVariable("ENGINE_URL") ?? "http://127.0.0.1:8099";
    sealed class FakeHebrew(Func<string, string?> f) : IHebrewModel
    {
        public List<string> Sent = [];
        public Task<string?> CorrectAsync(string s, CancellationToken c) { Sent.Add(s); return Task.FromResult(f(s)); }
    }
    static GrammarService Make(FakeHebrew h) => new(new LanguageToolChecker(() => Url), () => h);
    static string Fix(string s, IReadOnlyList<Issue> issues)
    {
        foreach (var i in issues.Where(i => i.Replacement != null).OrderByDescending(i => i.Start)) s = s[..i.Start] + i.Replacement + s[(i.Start + i.Length)..];
        return s;
    }

    [Theory]
    [InlineData("She dont likes it.", "don't")]
    [InlineData("I has a apple.", "I have an apple.")]
    [InlineData("Je suis allé a la plage avec mes ami.", "Je suis allé à la plage avec mes amis.")]
    [InlineData("Elles sont content de venir avec nous.", "Elles sont contentes de venir avec nous.")]
    [InlineData("Я пошол в магазин.", "Я пошёл в магазин.")]
    public async Task Offline_languages_are_fixed_and_never_sent_online(string text, string expected)
    {
        var h = new FakeHebrew(s => s);
        var r = await Make(h).CheckAsync(text, default);
        Assert.Contains(expected, Fix(text, r));
        Assert.Empty(h.Sent);
    }
    [Theory]
    [InlineData("I went to the store yesterday, and it was closed.")]
    [InlineData("Nous sommes allés au marché hier matin.")]
    [InlineData("Вчера мы ходили в кино с друзьями.")]
    [InlineData("Send it to bob@exmaple.com or https://exmaple.com/abuot please.")]
    [InlineData("Ich möchte heute Abend mit meinen Freunden ins Kino gehen.")] // another language: leave alone
    public async Task Correct_text_gets_no_marks(string text) => Assert.Empty(await Make(new FakeHebrew(s => s)).CheckAsync(text, default));

    [Fact] public async Task Hebrew_goes_to_the_model_once_then_comes_from_memory()
    {
        var h = new FakeHebrew(_ => "אני הולך הביתה עכשיו.");
        var g = Make(h);
        var r = await g.CheckAsync("אני הלך הביתה עכשיו.", default);
        await g.CheckAsync("אני הלך הביתה עכשיו.", default);
        Assert.Equal("הולך", Assert.Single(r).Replacement);
        Assert.Single(h.Sent);
    }
    [Fact] public async Task No_key_means_no_marks_and_a_clear_status()
    {
        var g = new GrammarService(new LanguageToolChecker(() => Url), () => null);
        Assert.Empty(await g.CheckAsync("אני הלך הביתה", default));
        Assert.Equal(HebrewStatus.NoKey, g.Hebrew);
    }
    [Fact] public async Task Engine_down_gives_no_marks_and_is_retried_later()
    {
        string url = "http://127.0.0.1:9";
        var g = new GrammarService(new LanguageToolChecker(() => url), () => null);
        Assert.Empty(await g.CheckAsync("She dont know.", default));
        Assert.False(g.EngineOk);
        url = Url;
        Assert.NotEmpty(await g.CheckAsync("She dont know.", default));
        Assert.True(g.EngineOk);
    }

    [Fact] public async Task Claude_request_carries_only_the_sentence_and_reads_the_reply()
    {
        using var l = new HttpListener(); l.Prefixes.Add("http://127.0.0.1:8123/"); l.Start();
        string body = "", key = "", beta = "";
        var server = Task.Run(async () =>
        {
            var c = await l.GetContextAsync();
            body = await new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEndAsync();
            key = c.Request.Headers["Authorization"] ?? ""; beta = c.Request.Headers["anthropic-beta"] ?? "";
            var reply = Encoding.UTF8.GetBytes("""{"id":"m","type":"message","role":"assistant","model":"claude-opus-5-6","stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":1,"output_tokens":1},"content":[{"type":"thinking","thinking":"","signature":"x"},{"type":"text","text":"{\"corrected\":\"אני הולך\"}"}]}""");
            c.Response.ContentType = "application/json"; c.Response.OutputStream.Write(reply); c.Response.Close();
        });
        var m = new ClaudeHebrewModel("test-key", ClaudeHebrewModel.DefaultModel, "http://127.0.0.1:8123");
        Assert.Equal("אני הולך", await m.CorrectAsync("אני הלך", default));
        await server;
        Assert.Equal("Bearer test-key", key);
        Assert.Contains("server-side-fallback", beta);
        var j = System.Text.Json.JsonDocument.Parse(body).RootElement;
        Assert.Equal("claude-opus-5-6", j.GetProperty("model").GetString());
        Assert.Equal("low", j.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Contains("אני הלך", j.GetProperty("messages").ToString());
    }
}
