using Gleanvolt.Providers.Contracts;

namespace Gleanvolt.Providers.Client;

/// <summary>
/// A source that keeps its own status, with a code and the words for it. When such a source throws while its status
/// already says what is wrong, the connection does not report the bare exception over it: Gleanvolt keeps the source's
/// own status, "needs the owner" and its code included.
/// </summary>
public interface IProviderStatusSource
{
    /// <summary>The source's status, or null before there is one.</summary>
    ProviderStatus? Status { get; }
}
