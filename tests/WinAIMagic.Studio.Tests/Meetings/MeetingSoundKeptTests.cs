using WinAIMagic.Core.Support;
using WinAIMagic.Studio.Meetings;
using Xunit;

namespace WinAIMagic.Studio.Tests;

/// <summary>The sound of a recording goes after the time the user chose; never before there is a text, and never unasked.</summary>
public sealed class MeetingSoundKeptTests : MeetingTestBase
{
    private readonly MeetingStore store;
    public MeetingSoundKeptTests() => store = Store();

    private Guid Meeting(double age = 0, MeetingStage stage = MeetingStage.Transcribed, bool text = true, bool? imported = null, params string[] files)
    {
        var m = new Meeting { Title = "Overleg", Date = DateTime.Now.AddDays(-age), Stage = stage, Imported = imported };
        store.Save(m);
        if (imported == null) Directory.SetCreationTime(store.Folder(m.Id), m.Date);
        foreach (var f in files.Length == 0 ? ["audio.m4a"] : files) File.WriteAllText(store.FileOf(m.Id, f), "geluid");
        if (text) store.Write(MeetingTranscriptTests.Example, m.Id, MeetingStore.TranscriptName);
        return m.Id;
    }

    [Fact]
    public void KeptAlwaysUnlessTheUserChooses()
    {
        Assert.Equal(-1, Settings.Shared.MeetingsKeepSound);
        var id = Meeting(age: 4_000);
        foreach (int days in new[] { -1, -7, 1, 5, int.MinValue, int.MaxValue }) Assert.Equal(0, store.DropOldSound(days));
        Assert.NotNull(store.Audio(id));
    }

    [Fact]
    public void OnlyTheSoundGoesAndBothTracks()
    {
        var old = Meeting(31, MeetingStage.Reported, true, null, "recording.wav", "others.m4a", "others.part.m4a", "hear.part.wav", "report.json", "words.json");
        var young = Meeting(29);
        Assert.Equal(1, store.DropOldSound(30));
        Assert.Equal(["meeting.json", "report.json", "transcript.json", "words.json"], Directory.GetFiles(store.Folder(old)).Select(Path.GetFileName).Order());
        Assert.NotNull(store.Audio(young));
        Assert.Null(store[young]!.SoundGone);
        // it is remembered, also after a restart
        Assert.NotNull(Store()[old]!.SoundGone);
        Assert.Equal(0, store.DropOldSound(30));
    }

    [Fact]
    public void WithoutATextTheSoundStays()
    {
        List<Guid> ids = [Meeting(400, MeetingStage.Recorded, false), Meeting(400, MeetingStage.Recording, false), Meeting(400, text: false), Meeting(400, MeetingStage.Recorded)];
        var broken = Meeting(400, text: false);
        File.WriteAllText(store.FileOf(broken, MeetingStore.TranscriptName), "{");
        var live = Meeting(400);
        store.Live = live;
        Assert.Equal(0, store.DropOldSound(0));
        foreach (var id in ids.Append(broken).Append(live)) Assert.NotNull(store.Audio(id));
    }

    /// <summary>An old file brought in today was not kept for a year yet; and what is being worked on stays.</summary>
    [Fact]
    public void CountedFromWhenItCameIn()
    {
        var old = Meeting(365, imported: true);
        Assert.Empty(store.SoundToDrop(7));
        Assert.Equal([old], store.SoundToDrop(7, DateTime.Now.AddDays(8)));
        Assert.Equal(0, store.DropOldSound(7, id => id == old, DateTime.Now.AddDays(8)));
        Assert.NotNull(store.Audio(old));
        // until the text is there
        Assert.Equal(1, store.DropOldSound(0));
        Assert.Null(store.Audio(old));
    }

    [Fact]
    public void ARecordingOfBeforeThisCanStillBeRead() => Assert.Null(MeetingJson.Copy(new Meeting { Title = "Oud" }).SoundGone);

    /// <summary>"Tot de tekst klaar is": the work itself lets the sound go.</summary>
    [Fact]
    public async Task TheWorkLetsTheSoundGoWhenTheTextIsThere()
    {
        Settings.Shared.MeetingsKeepSound = 0;
        var id = Recording(store, "Overleg").Id;
        var w = new MeetingWork(store, new MeetingTranscriptTests.FakeEars());
        w.Transcribe(id);
        await w.Settle();
        Assert.Equal(2, store.Transcript(id)!.Segments.Count);
        Assert.Null(store.Audio(id));
        Assert.NotNull(store[id]!.SoundGone);
    }
}
