# Finding your devices

> **Using Gleanvolt?** The user manual has this step by step: [Finding your devices](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/finding-devices/).

Since 1.5 Gleanvolt looks for no device itself: each plugin has a search of its own, on its page, for its own
device. The inverter plugins are in [gleanvolt-inverters](https://github.com/mpospisil/gleanvolt-inverters), the
charger plugins in [gleanvolt-chargers](https://github.com/mpospisil/gleanvolt-chargers); each README says what
its search tries. The wizard's device search, `gleanvolt-discover` and the `Gleanvolt.Discovery` library were
removed with the built-in inverter drivers. `gleanvolt discover` is kept only to say where the search went.

**Stop anything else that talks to the device first** (Home Assistant's SolaX or `huawei_solar` integration, evcc).
A SolaX device accepts very few Modbus TCP connections, and a Huawei EMMA only one, so while something else holds
one a search finds the port open and gets no reply.
