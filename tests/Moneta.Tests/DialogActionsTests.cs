using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;

namespace Moneta.Tests;

[TestClass]
public sealed class DialogActionsTests
{
    [TestMethod]
    public void DismissalReturnsOnlyAcknowledgementRefusalOrCancellation()
    {
        foreach (var kind in Enum.GetValues<DialogKind>())
        foreach (var buttons in Enum.GetValues<DialogButtons>())
        {
            var actions = DialogActions.For(buttons, kind);
            Assert.AreEqual(actions.Length, actions.Select(action => action.Choice).Distinct().Count());
            Assert.IsFalse(actions[^1].Destructive);
            Assert.AreEqual(buttons switch
            {
                DialogButtons.Ok => DialogChoice.Ok,
                DialogButtons.YesNo => DialogChoice.No,
                _ => DialogChoice.Cancel
            }, actions[^1].Choice);
        }
    }

    [TestMethod]
    public void DestructiveAndUnsavedActionsRetainExplicitDecisions()
    {
        CollectionAssert.AreEqual(new[]
        {
            new DialogAction(DialogChoice.Yes, "Dialog.Delete", true),
            new DialogAction(DialogChoice.No, "Dialog.No")
        }, DialogActions.For(DialogButtons.YesNo, DialogKind.Destructive));
        CollectionAssert.AreEqual(new[]
        {
            new DialogAction(DialogChoice.Yes, "Common.Save"),
            new DialogAction(DialogChoice.No, "Dialog.Discard", true),
            new DialogAction(DialogChoice.Cancel, "Common.Cancel")
        }, DialogActions.For(DialogButtons.SaveDiscardCancel, DialogKind.Question));
    }
}
