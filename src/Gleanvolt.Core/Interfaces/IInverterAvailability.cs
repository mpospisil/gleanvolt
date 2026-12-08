using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Interfaces;

/// <summary>Whether Gleanvolt can read the inverter behind its plugin. Registered only while it is behind one.</summary>
public interface IInverterAvailability
{
    InverterAvailability Current { get; }

    event Action? Changed;
}
