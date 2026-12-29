namespace Moneta.App;

/// <summary>
/// Implemented by secondary windows that may hold cancellable background work, dirty prompts,
/// or sensitive UI caches so a security lock can force-close them immediately without blocking
/// cryptographic key erasure in <see cref="Moneta.Infrastructure.Storage.ProtectedSession"/>.
/// </summary>
internal interface ILockClosable
{
    void ForceCloseForLock();
}
