using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Media;
using Spiderly.SourceGenerators.Tests.Infrastructure;
using System;
using System.Threading.Tasks;
using Xunit;
using static Spiderly.SourceGenerators.Tests.Infrastructure.GeneratedFileStepRuntimeHarness;

namespace Spiderly.SourceGenerators.Tests.Generators;

/// <summary>
/// The save's file step, run through the generated save, dry run and delete of a test entity: the check of each
/// changed address, the mark of each written address, and the delete after the commit of each replaced or deleted
/// row's file that no row holds.
/// </summary>
[Trait("Size", "medium")]
public class SaveFileStepRuntimeTests : IClassFixture<SaveFileStepRuntimeTests.WarmedProbe>
{
    private const string ImagePointer = "/posterDTO/imageUrl";

    /// <summary>
    /// Pays the probe's one compile and its first save's JIT of EF Core and Sqlite before the first test, as
    /// <see cref="GeneratedSaveProbeCollection"/> does, for its reason.
    /// Measured 2026-12-24 on the Factory box, the class run alone: the first test took 3 s with them and 163 ms without.
    /// </summary>
    public sealed class WarmedProbe : IAsyncLifetime
    {
        public async Task InitializeAsync()
        {
            await using GeneratedFileStepRuntimeHarness probe = new();
            await probe.InsertAsync(null);
        }

        public Task DisposeAsync() => Task.CompletedTask;
    }

    [Fact]
    public async Task Save_OfAnUploadsAddress_MarksItsRecordUsed_AndADryRunMarksNothing()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        string address = probe.PutFile($"{ImagePrefix}/a-poster-0123456789abcdef.png");
        await probe.AddPendingRecordAsync(address);

        await probe.DryRunAsync(0, address);
        Assert.Equal(UploadStatusCodes.Pending, await probe.RecordStatusAsync(address));

        long id = await probe.InsertAsync(address);
        Assert.Equal(UploadStatusCodes.Used, await probe.RecordStatusAsync(address));
        Assert.Equal(address, await probe.StoredImageAsync(id));
    }

    [Fact]
    public async Task Save_RefusesAnAddressOnAnotherHost_InADryRunToo()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        const string foreign = "https://elsewhere.example.test/poster.png";

        SpiderlyValidationException dryRun = await Assert.ThrowsAsync<SpiderlyValidationException>(() => probe.DryRunAsync(0, foreign));
        SpiderlyValidationException save = await Assert.ThrowsAsync<SpiderlyValidationException>(() => probe.InsertAsync(foreign));

        Assert.Equal([ImagePointer], dryRun.Errors.Keys);
        Assert.Equal([ImagePointer], save.Errors.Keys);
    }

    [Fact]
    public async Task Save_RefusesAStagedTmpAddress_WithUploadAgain_InADryRunToo()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        string staged = probe.PutFile($"{ImagePrefix}/_tmp/{Guid.NewGuid()}/{Guid.NewGuid()}.png");

        SpiderlyValidationException dryRun = await Assert.ThrowsAsync<SpiderlyValidationException>(() => probe.DryRunAsync(0, staged));
        SpiderlyValidationException save = await Assert.ThrowsAsync<SpiderlyValidationException>(() => probe.InsertAsync(staged));

        Assert.Contains("Upload the file again", Assert.Single(dryRun.Errors[ImagePointer]));
        Assert.Contains("Upload the file again", Assert.Single(save.Errors[ImagePointer]));
    }

    [Fact]
    public async Task AnAddressWithNoRecord_PassesWhenItsHeadFindsTheFile_AndIsRefusedWhenItDoesNot()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        string old = probe.PutFile($"{ImagePrefix}/7/an-old-poster.png");
        string missing = $"{ImagePrefix}/7/a-missing-poster.png";

        long id = await probe.InsertAsync(old);
        Assert.Equal(old, await probe.StoredImageAsync(id));

        SpiderlyValidationException dryRun = await Assert.ThrowsAsync<SpiderlyValidationException>(() => probe.DryRunAsync(id, missing));
        SpiderlyValidationException save = await Assert.ThrowsAsync<SpiderlyValidationException>(() => probe.UpdateAsync(id, missing));
        Assert.Equal([ImagePointer], dryRun.Errors.Keys);
        Assert.Equal([ImagePointer], save.Errors.Keys);
        Assert.Equal(old, await probe.StoredImageAsync(id));
    }

    [Fact]
    public async Task Replace_DeletesTheOldFileAfterTheCommit_WhenNoOtherRowHoldsIt()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        string old = probe.PutFile($"{ImagePrefix}/old-0000000000000001.png");
        string replacement = probe.PutFile($"{ImagePrefix}/new-0000000000000002.png");
        await probe.AddPendingRecordAsync(old);
        await probe.AddPendingRecordAsync(replacement);
        long id = await probe.InsertAsync(old);

        await probe.UpdateAsync(id, replacement);

        Assert.False(probe.FileExists(old));
        Assert.Null(await probe.RecordStatusAsync(old));
        Assert.True(probe.FileExists(replacement));
        Assert.Equal(UploadStatusCodes.Used, await probe.RecordStatusAsync(replacement));
    }

    [Fact]
    public async Task Replace_KeepsTheOldFile_WhenAnotherRowHoldsIt()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        string shared = probe.PutFile($"{ImagePrefix}/shared-0000000000000001.png");
        string replacement = probe.PutFile($"{ImagePrefix}/new-0000000000000002.png");
        long id = await probe.InsertAsync(shared);
        await probe.InsertAsync(shared);

        await probe.UpdateAsync(id, replacement);

        Assert.True(probe.FileExists(shared));
    }

    [Fact]
    public async Task Replace_InARetainReplacedBlobsColumn_KeepsTheOldFile()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        string old = probe.PutFile("Poster/CopiedImageUrl/old-0000000000000001.png");
        string replacement = probe.PutFile("Poster/CopiedImageUrl/new-0000000000000002.png");
        long id = await probe.InsertAsync(null, copiedImage: old);

        await probe.UpdateAsync(id, null, copiedImage: replacement);

        Assert.True(probe.FileExists(old));
    }

    [Fact]
    public async Task RowDelete_DeletesTheRowsFilesAndTheirRecords_AndKeepsARetainedColumnsFile()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        string image = probe.PutFile($"{ImagePrefix}/poster-0000000000000001.png");
        string copied = probe.PutFile("Poster/CopiedImageUrl/poster-0000000000000002.png");
        await probe.AddPendingRecordAsync(image);
        long id = await probe.InsertAsync(image, copiedImage: copied);

        await probe.DeleteAsync(id);

        Assert.False(probe.FileExists(image));
        Assert.Null(await probe.RecordStatusAsync(image));
        Assert.True(probe.FileExists(copied));
    }

    [Fact]
    public async Task SaveThatRollsBack_DeletesNoFileAndMarksNothing()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        string old = probe.PutFile($"{ImagePrefix}/old-0000000000000001.png");
        string replacement = probe.PutFile($"{ImagePrefix}/new-0000000000000002.png");
        long id = await probe.InsertAsync(old);
        await probe.AddPendingRecordAsync(replacement);

        await Assert.ThrowsAsync<InvalidOperationException>(() => probe.UpdateThenRollBackAsync(id, replacement));

        Assert.True(probe.FileExists(old));
        Assert.Equal(old, await probe.StoredImageAsync(id));
        Assert.Equal(UploadStatusCodes.Pending, await probe.RecordStatusAsync(replacement));
    }

    [Fact]
    public async Task EditorColumn_MarksEachImageOnTheMediaHostUsed_AndIgnoresAnImageOnAnotherHost()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        string ours = $"{MediaHost}/Poster/BodyImage/a-picture-0123456789abcdef.png";
        const string foreign = "https://elsewhere.example.test/a-picture.png";
        await probe.AddPendingRecordAsync(ours);
        await probe.AddPendingRecordAsync(foreign);

        await probe.InsertAsync(null, body: $"<p>Text</p><img src=\"{ours}\"><img src=\"{foreign}\">");

        Assert.Equal(UploadStatusCodes.Used, await probe.RecordStatusAsync(ours));
        Assert.Equal(UploadStatusCodes.Pending, await probe.RecordStatusAsync(foreign));
    }

    [Fact]
    public async Task EditorColumn_MarksAnImageUsed_WhenAnAttributeBeforeItsSrcHoldsARawGreaterThan()
    {
        await using GeneratedFileStepRuntimeHarness probe = new();
        string address = $"{MediaHost}/Poster/BodyImage/a-picture-0123456789abcdef.png";
        await probe.AddPendingRecordAsync(address);

        await probe.InsertAsync(null, body: $"<img alt=\"Ø > 10 mm\" src=\"{address}\">");

        Assert.Equal(UploadStatusCodes.Used, await probe.RecordStatusAsync(address));
    }

    [Fact]
    public async Task AnAppWithNoUploadRecord_SavesAndMarksNothing()
    {
        await using GeneratedFileStepRuntimeHarness probe = new(withUploadRecords: false);
        string address = probe.PutFile($"{ImagePrefix}/a-poster-0123456789abcdef.png");

        long id = await probe.InsertAsync(address);

        Assert.Equal(address, await probe.StoredImageAsync(id));
    }
}
