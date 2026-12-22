# Solar charging (the `Solar` mode)

> **Using Gleanvolt?** The user manual has this step by step: [Solar](https://mpospisil.github.io/gleanvolt/latest/en/using/modes/solar/). This page is the reference behind it.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/mode-solar-dark.svg">
  <img src="images/mode-solar.svg" width="100%"
       alt="Solar on a typical sunny day: the sun first fills the home battery, and sun the battery cannot take is exported. Only then does the car charge, from late morning to the afternoon, whenever the sun is strong enough.">
</picture>

The car gets the surplus once the home battery is full, and nothing is bought for it. The surplus, the
smoothing and the 6 A floor are the rules every mode shares: see [EV charge control](CHARGE_CONTROL.md).

## The battery gate

- **Start** at `BatteryFullSocPercent` (95 %) or above.
- **Stop** when the battery falls below `BatteryReleaseSocPercent` (90 %), and give the sun back to it.
- **An ageing pack may never show 95 %.** A battery inside the band that has taken less than
  `BatteryStallWatts` for `BatteryStallDwell` counts as full, and the log says so:
  *"Battery 93% has stopped taking charge; counted as full."*

Above the gate the current follows the 3-minute surplus between the 6 A floor and
`MaxChargingCurrentAmps`, and the car pauses below the floor.

## When it ends

Like every solar mode: the car full or unplugged, or no sun left today that clears the 6 A floor
([How every mode waits and ends](CHARGE_CONTROL.md#how-every-mode-waits-and-ends)).

```jsonc
"ChargeControl": {
  "BatteryFullSocPercent": 95,     // Solar starts at or above this
  "BatteryReleaseSocPercent": 90,  // ...and stops below this
  "BatteryStallDwell": "00:10:00", // a battery in the band taking < BatteryStallWatts this long counts as full
  "BatteryStallWatts": 100
}
```

To start the car earlier on a sunny day, while still filling the battery by evening, use
[`Forecasted`](MODE_FORECASTED.md).
