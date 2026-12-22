using Xunit;

namespace WinAIMagic.Engine.Tests;

/// <summary>How many answers the Studio's agents get at once, and the context of each, on cards of any size.</summary>
public class TeamPlanTests : EngineTest
{
    private static GGUFIndex Qwen4 => TestModels.IndexOf(ModelCatalog.Shared.Model("qwen4-35b-a3b-q4")!);

    private static SystemInfo Pc(int vramGb, int ramGb = 64) =>
        SystemInfo.Simulated(vramGb == 0 ? FakeGpuBackend.Cpu() : FakeGpuBackend.Nvidia(vramGb), ramGb, 8);

    private static (int Slots, int Context)? Team(GGUFIndex index, SystemInfo s, int wanted = 4) =>
        MemoryPlanner.Team(index, s, false, EngineKind.Llama, wanted);

    /// <summary>What the team's contexts take fits beside the dense weights on the card.</summary>
    private static void FitsOnTheCard(GGUFIndex index, SystemInfo s, (int Slots, int Context) team)
    {
        var plan = MemoryPlanner.Plan(index, s, team.Slots * team.Context, false);
        Assert.True(plan.FitsInMemory);
        Assert.Equal(999, plan.GpuLayers);
        Assert.True(plan.VramPredicted <= MemoryPlanner.LlamaVramLimit(s), $"{plan.VramPredicted.Gb()} op een kaart met {MemoryPlanner.LlamaVramLimit(s).Gb()}");
    }

    /// <summary>A card with room for every expert and the contexts: each agent gets what its model was made for, or what fits.</summary>
    [Fact]
    public void EveryStudioAgentGetsTheModelsWholeContextWhenItFits()
    {
        var model = TestModels.Index("qwen35moe", 40, 2_678_180_352, 491_782_144, contextLength: 262_144);
        var s = Pc(80, 128);
        Assert.Equal((4, 262_144), Team(model, s));
        FitsOnTheCard(model, s, (4, 262_144));
        Assert.Empty(MemoryPlanner.Plan(model, s, 4 * 262_144, false).HostExpertLayers);
    }

    /// <summary>A 16 GB card: four at once, and at least half of what the card has beside the dense weights stays for experts.</summary>
    [Fact]
    public void AMiddleCardKeepsRoomForExperts()
    {
        var s = Pc(16);
        var team = Team(Qwen4, s)!.Value;
        Assert.Equal(4, team.Slots);
        Assert.InRange(team.Context, 49_152, 65_536);
        FitsOnTheCard(Qwen4, s, team);
        var alone = MemoryPlanner.Plan(Qwen4, s, 65_536, false);
        var shared = MemoryPlanner.Plan(Qwen4, s, team.Slots * team.Context, false);
        Assert.True(shared.GpuExperts * 2 >= alone.GpuExperts, $"{shared.GpuExperts.Gb()} van {alone.GpuExperts.Gb()}");
    }

    [Fact]
    public void StudioContextsShrinkTogetherWhenMemoryIsShort()
    {
        // an 8 GB card writes fewer answers at once, and each agent keeps a context it can work with
        var s = Pc(8);
        var team = Team(Qwen4, s)!.Value;
        Assert.InRange(team.Slots, 2, 3);
        Assert.InRange(team.Context, MemoryPlanner.LeastAgentContext, 65_536);
        Assert.Equal(0, team.Context % 4096);
        FitsOnTheCard(Qwen4, s, team);
    }

    /// <summary>Qwen4 is made for a million tokens: an agent does not take the room of the others.</summary>
    [Fact]
    public void AMillionTokenModelDoesNotTakeTheTeamsRoom()
    {
        foreach (int vram in new[] { 12, 16, 24, 32, 48 })
        {
            var s = Pc(vram, 128);
            var team = Team(Qwen4, s)!.Value;
            Assert.True(team.Context < 1_048_576);
            Assert.True(team.Context >= MemoryPlanner.SmallAgentContext, $"{vram} GB: {team}");
            FitsOnTheCard(Qwen4, s, team);
        }
    }

    /// <summary>Without a card the contexts lie in RAM, which has the room when the model fits.</summary>
    [Fact]
    public void WithoutACardTheContextsAreInRam()
    {
        var team = Team(Qwen4, Pc(0, 64))!.Value;
        Assert.Equal((4, 65_536), team);
        Assert.True(MemoryPlanner.Plan(Qwen4, Pc(0, 64), team.Slots * team.Context, false).FitsInMemory);
    }

    /// <summary>A model that reads from the SSD, or on the main engine: one answer at a time with the usual context.</summary>
    [Fact]
    public void AModelThatDoesNotFitWritesOneAnswerAtATime()
    {
        var glm = TestModels.IndexOf(ModelCatalog.Shared.Model("glm-5.3-flash-q4")!);
        Assert.Null(Team(glm, Pc(16, 32)));
        Assert.Null(Team(glm, Pc(16, 128)));
        Assert.Null(MemoryPlanner.Team(Qwen4, Pc(24, 128), false, EngineKind.Tiered, 4));
        Assert.Null(Team(Qwen4, Pc(16), wanted: 1));
        Assert.Null(Team(Qwen4, Pc(8, 16)));
    }

    private static GGUFIndex Of(string id) => TestModels.IndexOf(ModelCatalog.Shared.Model(id)!);

    /// <summary>The team's plan on `s`, as EngineHost makes it for the Studio.</summary>
    private static MemoryPlan TeamPlan(GGUFIndex index, SystemInfo s, int wanted = 4, ulong beside = 0) =>
        MemoryPlanner.Plan(index, s, MemoryPlanner.Team(index, s, false, EngineKind.Llama, wanted, beside) is { } t ? t.Slots * t.Context : MemoryPlanner.ContextSize(index, s, 65_536, false, EngineKind.Llama), false);

    /// <summary>The second model never takes what the first one uses, on any PC: both plans together stay within the card and the RAM.</summary>
    [Fact]
    public void TheSecondModelFitsBesideTheFirst()
    {
        int beside = 0;
        foreach (int vram in new[] { 0, 8, 12, 16, 24, 48, 96 })
            foreach (int ram in new[] { 32, 64, 96, 128, 192 })
                foreach (var id in new[] { "qwen4-35b-a3b-iq4xs", "qwen3-coder-next-q4", "ministral-3-8b-q4", "ling-3.0-tiny-q4" })
                {
                    var s = Pc(vram, ram);
                    var first = TeamPlan(Qwen4, s);
                    if (MemoryPlanner.Second(Of(id), s, first, 3) is not { } second) continue;
                    beside++;
                    Assert.True(second.Plan.FitsInMemory);
                    Assert.InRange(second.Slots, 1, 3);
                    Assert.True(second.Context >= MemoryPlanner.LeastAgentContext, $"{vram}/{ram} {id}: {second.Context}");
                    ulong card = Math.Min(first.VramPredicted, MemoryPlanner.LlamaVramLimit(s)) + (second.OnCard ? second.Plan.VramPredicted : 0);
                    ulong inRam = first.RamExperts + (vram == 0 ? first.VramPredicted : 0) + second.Plan.RamExperts + (second.OnCard ? 0 : second.Plan.Dense + second.Plan.Overhead);
                    Assert.True(vram == 0 || card <= MemoryPlanner.LlamaVramLimit(s), $"{vram}/{ram} {id}: {card.Gb()} op de kaart");
                    Assert.True(inRam <= s.RamTotal - s.RamMargin, $"{vram}/{ram} {id}: {inRam.Gb()} in het RAM");
                }
        Assert.True(beside > 20, $"{beside}");
    }

    /// <summary>A 16 GB card is full with the team's experts, so the second model works on the processor; a large card holds both.</summary>
    [Fact]
    public void TheSecondModelIsOnTheCardOnlyWithRoomThere()
    {
        var second = Of("qwen4-35b-a3b-iq4xs");
        Assert.False(MemoryPlanner.Second(second, Pc(16, 96), TeamPlan(Qwen4, Pc(16, 96)), 3)!.OnCard);
        // the team would give its agents all the rest of a large card; with a second model it leaves that its place
        var large = Pc(80, 128);
        ulong beside = MemoryPlanner.OnTheCard(second, large, 3);
        Assert.False(MemoryPlanner.Second(second, large, TeamPlan(Qwen4, large), 3)!.OnCard);
        Assert.True(MemoryPlanner.Second(second, large, TeamPlan(Qwen4, large, beside: beside), 3)!.OnCard);
        Assert.True(MemoryPlanner.Team(Qwen4, large, false, EngineKind.Llama, 4, beside)!.Value.Context >= MemoryPlanner.AgentContext);
        // a card without room for both gives the team what it would have alone
        Assert.Equal(Team(Qwen4, Pc(32)), MemoryPlanner.Team(Qwen4, Pc(32), false, EngineKind.Llama, 4, beside));
        Assert.False(MemoryPlanner.Second(second, Pc(0, 96), TeamPlan(Qwen4, Pc(0, 96)), 3)!.OnCard);
        // no room: 32 GB holds one of the two
        Assert.Null(MemoryPlanner.Second(second, Pc(0, 32), TeamPlan(Qwen4, Pc(0, 32)), 3));
        // a model that reads from the SSD uses all there is
        Assert.Null(MemoryPlanner.Second(second, Pc(16, 64), TeamPlan(Of("glm-5.3-flash-q4"), Pc(16, 64)), 3));
        // and the image model's share stays free
        var s = Pc(0, 96);
        Assert.Null(MemoryPlanner.Second(second, s, TeamPlan(Qwen4, s), 3, reserve: 60UL << 30));
    }

    /// <summary>An agent's picture beside the engines: on the card only with what is really free there.</summary>
    [Fact]
    public void AnImageBesideTheEnginesUsesOnlyTheFreeCard()
    {
        var size = new ImageSize(512, 512);
        var s = Pc(16);
        Assert.True(ImagePlanner.For(size, s).OnCard);
        Assert.False(ImagePlanner.For(size, ImagePlanner.Beside(s with { VramFree = 1_000_000_000 })).OnCard);
        Assert.True(ImagePlanner.For(size, ImagePlanner.Beside(s with { VramFree = 14_000_000_000 })).OnCard);
        Assert.False(ImagePlanner.For(size, ImagePlanner.Beside(s)).OnCard);   // no reading of the card
        Assert.False(ImagePlanner.For(size, ImagePlanner.Beside(Pc(0))).OnCard);
    }

    /// <summary>DeepSeek's compute buffers grow with the context (measured on the Mac, an estimate here): a setting of a million
    /// tokens gets what the card can hold, and the default of 64K costs what it did.</summary>
    [Fact]
    public void DeepSeekContextStaysUnderTheGPULimit()
    {
        var index = TestModels.IndexOf(ModelCatalog.Shared.Model("deepseek-v4.1-flash-compact")!);
        var s = Pc(16, 128);
        int room = MemoryPlanner.ContextRoom(index, s, false, EngineKind.Llama)!.Value;
        Assert.InRange(room, 65_536, 200_000);
        var plan = MemoryPlanner.Plan(index, s, room, false);
        Assert.True(plan.VramPredicted <= MemoryPlanner.LlamaVramLimit(s));
        // the part beyond 64K: 21,100 bytes per token as the Mac measured, less what the 8-bit cache saves
        var usual = MemoryPlanner.Plan(index, s, 65_536, false);
        ulong perToken = (MemoryPlanner.Plan(index, s, 131_072, false).Overhead - usual.Overhead) / 65_536;
        Assert.InRange(perToken, 19_000UL, 21_500UL);
        Assert.True(usual.Overhead < 3_500_000_000);
    }
}
