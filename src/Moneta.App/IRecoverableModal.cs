namespace Moneta.App;

/// <summary>
/// Implemented by financial modal windows whose unvalidated form state should be preserved
/// (as non-WPF <see cref="ModalDraftState"/>) across a lock/unlock cycle without auto-submitting.
/// Must never capture authentication credentials, passwords, or secrets.
/// </summary>
internal interface IRecoverableModal
{
    ModalDraftState? CaptureDraftState();
    void RestoreDraftState(ModalDraftState state);
}
