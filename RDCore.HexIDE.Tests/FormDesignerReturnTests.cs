using Avalonia;
using RDCore.SDK.Client;
using RDCore.SDK.Platform.Protocol;

namespace RDCore.HexIDE.Tests;

// The user comes back to the designer: the same text is shown again, as a picture file of the form may have changed on disk.
public sealed partial class FormDesignerTests
{
    private async Task OpenWithPictureAsync()
    {
        server.Png = [1];
        await designer.OpenAsync();
    }

    [TestMethod]
    public async Task Coming_back_draws_the_picture_that_the_files_give_now()
    {
        await OpenWithPictureAsync();
        var asked = server.Shown.Count;
        server.Png = [2];

        await designer.LookAgainAsync();

        Assert.HasCount(asked + 1, server.Shown);
        Assert.AreEqual(server.Shown[^2].Text, server.Shown[^1].Text);
        CollectionAssert.AreEqual(new byte[] { 2 }, designer.Picture!.Png);
    }

    [TestMethod]
    public async Task The_same_answer_changes_nothing()
    {
        await OpenWithPictureAsync();
        await designer.SelectAsync([Control("ok")]);
        var picture = designer.Picture;
        var asked = server.Shown.Count;
        var changes = 0;
        designer.Changed += () => changes++;

        await designer.LookAgainAsync();

        Assert.HasCount(asked + 1, server.Shown);
        Assert.AreSame(picture, designer.Picture);
        Assert.AreEqual(0, changes);
    }

    [TestMethod]
    [DoNotParallelize]
    public void A_return_that_many_events_tell_of_is_one_request() => OnOneThread(async () =>
    {
        await OpenWithPictureAsync();
        var asked = server.Shown.Count;
        var answer = new TaskCompletionSource();
        server.ShowsGoOn = answer.Task;

        var sent = new TaskCompletionSource();
        server.Showing = () => sent.TrySetResult();

        // Before the request goes, and while it is on its way.
        var first = designer.LookAgainAsync();
        var second = designer.LookAgainAsync();
        await sent.Task;
        var third = designer.LookAgainAsync();
        answer.SetResult();
        await Task.WhenAll(first, second, third);
        await designer.LookAsync();

        Assert.HasCount(asked + 1, server.Shown);
    });

    [TestMethod]
    public async Task A_return_while_an_action_runs_asks_nothing_of_its_own()
    {
        await OpenWithPictureAsync();
        var asked = server.Shown.Count;
        var answer = new TaskCompletionSource();
        server.EditsGoOn = answer.Task;
        var moving = designer.PlaceAsync([(Control("ok"), new Rect(20, 30, 80, 24))]);

        var back = designer.LookAgainAsync();
        answer.SetResult();
        await Task.WhenAll(moving, back);
        await designer.LookAsync();

        // The action's own picture is the one request.
        Assert.HasCount(asked + 1, server.Shown);
    }

    [TestMethod]
    public async Task An_answer_to_a_return_leaves_a_control_that_was_moved_meanwhile_where_it_was_put()
    {
        await OpenWithPictureAsync();
        server.Png = [2];
        var shown = new TaskCompletionSource();
        var edited = new TaskCompletionSource();
        server.ShowsGoOn = shown.Task;
        server.EditsGoOn = edited.Task;
        var back = designer.LookAgainAsync();
        var moving = designer.PlaceAsync([(Control("ok"), new Rect(20, 30, 80, 24))]);

        shown.SetResult();
        await back;

        Assert.AreEqual(20, Control("ok").Bounds.Left);
        edited.SetResult();
        await moving;
    }

    [TestMethod]
    [DoNotParallelize]
    public void A_picture_dropped_for_an_action_that_draws_nothing_is_applied_at_the_next_return() => OnOneThread(async () =>
    {
        await OpenWithPictureAsync();
        server.Png = [2];
        server.Rename = Renaming();
        // A module written while the server is asked: the rename writes nothing and draws nothing.
        server.Meanwhile = () => files.Put(Module, files.Text(Module) + "' theirs\r\n");
        var answer = new TaskCompletionSource();
        server.ShowsGoOn = answer.Task;
        var back = designer.LookAgainAsync();
        var renaming = designer.RenameAsync(new DesignerControlName { Name = "ok" }, "go");
        answer.SetResult();
        await back;
        Assert.IsFalse(await renaming);
        CollectionAssert.AreEqual(new byte[] { 1 }, designer.Picture!.Png);

        await designer.LookAgainAsync();

        CollectionAssert.AreEqual(new byte[] { 2 }, designer.Picture!.Png);
    });

    [TestMethod]
    public async Task After_a_picture_that_failed_the_same_answer_as_before_is_applied()
    {
        await OpenWithPictureAsync();
        server.Failures[RDCorePlatformProtocol.DesignerShow] = new InvalidOperationException("gone");
        await designer.LookAgainAsync();
        Assert.AreNotEqual("", designer.Status);
        server.Failures.Clear();

        await designer.LookAgainAsync();

        Assert.AreEqual("", designer.Status);
    }
}
