using System.Text.Json.Nodes;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Chat.Tests;

/// <summary>Glimmer 1.5 and Mistral 5: templates that stop on an effort they do not know, and have no off (the Mac's fdcf9cf, fcf0c5b).</summary>
public class ThinksAlwaysTests : ChatTest
{
    private static List<ChatMessage> History() => [new() { Role = ChatRole.User, Text = "Hallo" }];

    [Theory]
    [InlineData("glimmer", "low", "low")]
    [InlineData("glimmer", "medium", "medium")]
    [InlineData("glimmer", "high", "high")]
    [InlineData("glimmer", "max", "xhigh")]
    [InlineData("mistral5", "low", "low")]
    [InlineData("mistral5", "medium", "high")]
    [InlineData("mistral5", "high", "high")]
    [InlineData("mistral5", "max", "max")]
    public void ItGetsOnlyTheEffortsItsTemplateKnows(string family, string chosen, string sent)
    {
        var chat = new ChatClient { ModelFamily = () => family };
        Settings.Shared.ReasoningEffort = chosen;
        foreach (var thinking in new[] { true, false })
        {
            Settings.Shared.Thinking = thinking;
            var body = chat.StreamBody(History(), null);
            var kwargs = body["chat_template_kwargs"]!;
            Assert.Equal(thinking ? sent : "low", kwargs["reasoning_effort"]!.GetValue<string>());
            Assert.True(kwargs["enable_thinking"]!.GetValue<bool>());
            if (!thinking) Assert.Equal(ChatClient.GlimmerLeastThinking, body["thinking_budget_tokens"]!.GetValue<int>());
        }
    }

    [Theory]
    [InlineData("glimmer")]
    [InlineData("mistral5")]
    public void ThinkingOffIsAShortThought(string family)
    {
        var body = new JsonObject { ["max_tokens"] = 400, ["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false } };
        ChatClient.NoThinking(body, family);
        Assert.True(body["chat_template_kwargs"]!["enable_thinking"]!.GetValue<bool>());
        Assert.Equal("low", body["chat_template_kwargs"]!["reasoning_effort"]!.GetValue<string>());
        Assert.Equal(ChatClient.GlimmerLeastThinking, body["thinking_budget_tokens"]!.GetValue<int>());
        Assert.Equal(400 + ChatClient.GlimmerLeastThinking, body["max_tokens"]!.GetValue<int>());
        // a request about a conversation that thinks keeps its effort, so the engine need not read it all again
        var later = new JsonObject { ["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = true, ["reasoning_effort"] = "high" } };
        ChatClient.NoThinking(later, family);
        Assert.Equal("high", later["chat_template_kwargs"]!["reasoning_effort"]!.GetValue<string>());
        Assert.Null(later["max_tokens"]);
    }

    [Fact]
    public void TheirMakersSampling()
    {
        var glimmer = new ChatClient { ModelFamily = () => "glimmer" }.StreamBody(History(), null);
        Assert.Equal((0.95, 64, 0.0), (glimmer["top_p"]!.GetValue<double>(), glimmer["top_k"]!.GetValue<int>(), glimmer["min_p"]!.GetValue<double>()));
        var mistral = new ChatClient { ModelFamily = () => "mistral5" }.StreamBody(History(), null);
        Assert.Equal((1.0, 0, 0.005), (mistral["top_p"]!.GetValue<double>(), mistral["top_k"]!.GetValue<int>(), mistral["min_p"]!.GetValue<double>()));
    }

    /// <summary>Documents and images know only the model's id.</summary>
    [Theory]
    [InlineData("mistral-5-nano-q4", "mistral5")]
    [InlineData("mistral-5-nano-compact", "mistral5")]
    [InlineData("mistral-5-flash-compact", "mistral5")]
    [InlineData("muse-glimmer-1.5-30b-q4", "glimmer")]
    [InlineData("ministral-3-8b-q4", null)]
    [InlineData("glm-5.3-flash-q4", null)]
    public void ThinksAlwaysById(string id, string? family) => Assert.Equal(family, ChatClient.ThinksAlways(id));
}
