namespace Moneta.Core.Presentation;

/// <summary>
/// Coordinates attachment counts and atomic transaction-ID reassignments (Move, Cut/Paste,
/// ConvertToTransfer, Undo/Redo) between <see cref="MainViewModel"/> and workspace attachment staging.
/// </summary>
public interface IAttachmentLedgerCoordinator
{
    int GetAttachmentCount(Guid transactionId);
    void ReassignAttachments(IReadOnlyDictionary<Guid, Guid> mapping);
}
