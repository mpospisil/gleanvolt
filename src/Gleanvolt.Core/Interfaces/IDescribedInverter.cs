using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>
/// The inverter as its plugin described it, for the REST API's <c>/site</c>: registered only while the inverter is
/// behind a plugin. <see cref="Current"/> is the last description, kept across restarts; null before any plugin gave one.
/// </summary>
public interface IDescribedInverter
{
    DescribedInverterDevice? Current { get; }
}
