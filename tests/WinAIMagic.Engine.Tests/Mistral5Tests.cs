using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Engine.Tests;

/// <summary>Mistral 5 Nano (4 bit, and smaller) and Flash (2-bit experts). Every plan here is computed; none was loaded on a PC.</summary>
public class Mistral5Tests : EngineTest
{
    private static ModelInfo Model(string id) => ModelCatalog.Shared.Model(id)!;

    private static SystemInfo Pc(int vram, int ram) =>
        SystemInfo.Simulated(vram == 0 ? FakeGpuBackend.Cpu() : FakeGpuBackend.Nvidia(vram), ram, 20);

    private static MemoryPlan PlanOf(ModelInfo m, SystemInfo s)
    {
        var index = TestModels.IndexOf(m);
        return MemoryPlanner.Plan(index, s, MemoryPlanner.ContextSize(index, s, 65_536, false, EngineKind.Llama), false);
    }

    [Fact]
    public void InTheCatalogButNotRecommended()
    {
        foreach (var id in new[] { "mistral-5-nano-q4", "mistral-5-nano-compact", "mistral-5-flash-compact", "muse-glimmer-1.5-30b-q4" })
        {
            var m = Model(id);
            Assert.False(m.Recommend);
            Assert.Equal("llama", m.Engine);
            // MTP is not measured on a PC, and its file would take 3.5 GB of the card that no plan counts
            Assert.False(m.HasMtp);
            foreach (var (vram, ram) in new[] { (24, 128), (16, 128), (16, 32), (8, 32), (0, 32), (0, 8) })
                Assert.NotEqual(id, MemoryPlanner.Recommended(ModelCatalog.Shared.Models, Pc(vram, ram))?.Id);
        }
        // a licence of its own, shown before the download
        Assert.All(ModelCatalog.Shared.Models.Where(m => m.Family == "mistral5"), m => Assert.Equal("mistral-5", m.License));
        Assert.True(File.Exists(Path.Combine(RepoRoot, "engine", "tiered", "LICENSE.mistral-5")));
    }

    /// <summary>Which PC holds which one whole: Nano Q4 from 64 GB of RAM, Compact from 32 GB with a card, Flash from 128 GB.</summary>
    [Theory]
    [InlineData("mistral-5-nano-q4", 16, 64, true)]
    [InlineData("mistral-5-nano-q4", 8, 64, true)]
    [InlineData("mistral-5-nano-q4", 0, 64, true)]
    [InlineData("mistral-5-nano-q4", 16, 32, false)]
    [InlineData("mistral-5-nano-compact", 16, 32, true)]
    [InlineData("mistral-5-nano-compact", 8, 32, true)]
    [InlineData("mistral-5-nano-compact", 0, 32, false)]
    [InlineData("mistral-5-nano-compact", 8, 16, false)]
    [InlineData("mistral-5-flash-compact", 24, 128, true)]
    [InlineData("mistral-5-flash-compact", 16, 128, true)]
    [InlineData("mistral-5-flash-compact", 24, 64, false)]
    [InlineData("mistral-5-flash-compact", 8, 32, false)]
    public void EveryPcGetsAPlan(string id, int vram, int ram, bool fits)
    {
        var m = Model(id);
        var plan = PlanOf(m, Pc(vram, ram));
        Assert.True(plan.ContextSize >= 16_384);
        Assert.Equal(fits ? PlanLabel.FitsInVramRam : PlanLabel.StreamsFromSsd, plan.Label);
        Assert.Equal(fits ? MemoryPlanner.Fit.Fits : MemoryPlanner.Fit.Streams, MemoryPlanner.FitFor(m, Pc(vram, ram)));
    }

    /// <summary>Flash's file has an MTP layer the app does not run: it must not count as memory.</summary>
    [Fact]
    public void ALayerThatIsNotLoadedIsNotCounted()
    {
        byte[] File3(uint mtp) => TestModels.WriteGguf(new (string, uint, object)[]
        {
            ("general.architecture", 8, "nemochonk"), ("nemochonk.block_count", 4, 3u), ("nemochonk.nextn_predict_layers", 4, mtp),
        }, new (string, ulong)[]
        {
            ("token_embd.weight", 0), ("blk.1.ffn_up_exps.weight", 100), ("blk.2.ffn_up_exps.weight", 300), ("blk.2.nextn.eh_proj.weight", 600),
        });
        GGUFIndex Load(uint mtp)
        {
            var path = Path.Combine(Root, $"m{mtp}.gguf");
            var body = File3(mtp);
            Directory.CreateDirectory(Root);
            File.WriteAllBytes(path, body);
            return GGUFIndex.Load(new[] { path }, new[] { (ulong)body.Length + 1000 });
        }
        var with = Load(1);
        Assert.Equal(100UL, with.DenseBytes);
        Assert.Equal(200UL, with.ExpertBytes);
        Assert.Equal(500UL, Load(0).ExpertBytes);
    }
}

/// <summary>Muse Glimmer 1.5 30B Q4 (Meta): dense, for a card of 24 GB. Computed plans.</summary>
public class GlimmerTests : EngineTest
{
    [Fact]
    public void WholeOnACardOf24GB()
    {
        var m = ModelCatalog.Shared.Model("muse-glimmer-1.5-30b-q4")!;
        Assert.True(m.IsPlain);
        // the second engine does not know its vision file and would not start with it
        Assert.Null(m.Vision);
        Assert.Null(ModelCatalog.Shared.VisionFor(m));
        var index = TestModels.IndexOf(m);
        MemoryPlan At(int vram, int ram)
        {
            var s = SystemInfo.Simulated(FakeGpuBackend.Nvidia(vram), ram, 20);
            return MemoryPlanner.Plan(index, s, MemoryPlanner.ContextSize(index, s, 65_536, false, EngineKind.Llama), false);
        }
        var big = At(24, 64);
        Assert.Equal((999, 65_536, true), (big.GpuLayers, big.ContextSize, big.FitsInMemory));
        // a 16 GB card runs a part of it on the processor, with a small context
        var small = At(16, 64);
        Assert.InRange(small.GpuLayers, 1, 51);
        Assert.Equal(MemoryPlanner.PlainSmallContext, small.ContextSize);
    }
}
