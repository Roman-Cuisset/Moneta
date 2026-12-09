namespace Moneta.App;

internal enum DialogKind { Information, Success, Question, Confirmation, Warning, Error, Destructive }
internal enum DialogButtons { Ok, YesNo, ConfirmCancel, RetryCancel, SaveDiscardCancel }
internal enum DialogChoice { Ok, Yes, No, Cancel, Confirm, Retry }

internal readonly record struct DialogAction(DialogChoice Choice, string Label, bool Destructive = false);

internal static class DialogActions
{
    // The last action is both the initial default and the result of dismissing the window.
    internal static DialogAction[] For(DialogButtons buttons, DialogKind kind) => buttons switch
    {
        DialogButtons.Ok => [new(DialogChoice.Ok, "Dialog.Ok")],
        DialogButtons.YesNo =>
        [
            kind == DialogKind.Destructive ? new(DialogChoice.Yes, "Dialog.Delete", true) : new(DialogChoice.Yes, "Dialog.Yes"),
            new(DialogChoice.No, "Dialog.No")
        ],
        DialogButtons.ConfirmCancel => [new(DialogChoice.Confirm, "Dialog.Confirm"), new(DialogChoice.Cancel, "Common.Cancel")],
        DialogButtons.RetryCancel => [new(DialogChoice.Retry, "Dialog.Retry"), new(DialogChoice.Cancel, "Common.Cancel")],
        DialogButtons.SaveDiscardCancel =>
        [
            new(DialogChoice.Yes, "Common.Save"),
            new(DialogChoice.No, "Dialog.Discard", true),
            new(DialogChoice.Cancel, "Common.Cancel")
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(buttons))
    };
}
