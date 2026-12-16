# At the charger: the rounds

For the **elsewhere** route. The upper part is for you (the agent) and the person lending the computer; the
**handouts** are for the person at the charger. Fill in the `<…>` and give them their round's handout, as a message
or on paper. Keep the words plain; it's written for someone who isn't technical.

## Before the computer leaves (you and the lender)

- Gleanvolt (1.5 or later), the friend's **inverter plugin** and the charger plugin's image, running and accepted
  under **Settings → Plugins**. Set up and checked at the lender's place, apart from the devices' addresses. Without
  an inverter reading Gleanvolt never reads the charger, so the handout's first step sets the inverter's address
  too. If something else (the friend's own Gleanvolt) already reads the inverter, it's stopped for the loan.
- **`CHARGE_CONTROL_DRY_RUN=true`** in the compose install's `.env` for round 1 (the compose file maps it to
  `ChargeControl__DryRun`; a line by that name in `.env` is ignored): Gleanvolt then sends the plugin nothing, and the
  logs say what it *would* have sent. Check the plugin's page says dry run. The charging mode stays **Off**.
- **Ask whether anything else controls or reads the charger** (Home Assistant, evcc, the inverter's energy manager,
  a load balancer). Many chargers serve one client, and two controllers fight: the friend switches it off for the
  loan. Each handout gets that line, filled in.
- **Anything the interface needs switched on** (step 2: a Modbus setting in the app, a licence, an installer tool)
  is done before the computer leaves, by whoever can. If only the installer can, wait for them.
- The web UI's password is the lender's to give the friend, in person or by their own message: never through you.
- A fixed hostname the friend can type (`http://<hostname>.local:8090`), since you won't know the address their
  router gives it. A network cable, or Wi-Fi set up for their network.
- Keep the logs: don't recreate a container until the computer is back; raise `logging: max-size` for the loan if
  the compose file sets one. Save them when it's back (`docker logs <container> > <file>`), for Gleanvolt and the
  plugin.
- `<date>`: not a fixed day. "when you've done all three recordings", with a latest date the lender can live with.
- **Round 2 only** sets `CHARGE_CONTROL_DRY_RUN=false` before the computer leaves, and the handout says what will
  change.

## When it comes back (you)

Round 1: the recordings become test data (step 8), the screenshots are the reference for step 7, and the logs show
whether the plugin read steadily (errors, reconnects) and what Gleanvolt would have sent. Fix the readings, and plan
round 2 only when all three states match the app.

Round 2: the logs and the friend's notes say whether the current changed, whether the car paused and resumed, and
whether a stop held. If anything didn't, it stays **expected**, and the pull request says why. Set
`CHARGE_CONTROL_DRY_RUN` back to what the lender wants, and ask the friend whether the car charges normally from
the charger's own app again (round 2's last step).

---

## Handout, round 1: readings only

Thank you for trying this. Nothing in this round changes anything on your charger: the computer only reads it.

1. Plug the computer into your router with the network cable, and into power. Wait 5 minutes.
2. `<If something else controls the charger: "Switch off <it> until you give the computer back.">`
3. On a phone or computer on your home network, open **http://<hostname>.local:8090** and sign in with the password
   `<lender>` gave you.
4. Go to **Settings → Plugins**. First the inverter: press **Open** next to it, then **Search** (or type its
   address: `<where>`), and save. It should say it's connected.
5. Back on **Settings → Plugins**, press **Open** next to the charger. Under its address, press **Search**. If it
   doesn't find it, type its address: `<how to find it in their router or app>`. Then save. It should say it's
   connected. **If either doesn't**, take a screenshot of the page, send it to `<lender>`, and stop here.
6. Do this three times, once for each state below: on the same page, under **Recording for testers**, press
   **Start recording**; wait two minutes; take a screenshot of **`<the charger's app>`**; press **Stop**, then
   **Download**.
   - **No car plugged in.**
   - **The car plugged in, not charging** (the car's own timer, or paused in the charger's app).
   - **The car charging.**
7. Send the three recordings and the three screenshots to `<lender>`, saying which is which. Note the time of each
   screenshot, if it doesn't show it.
8. Leave the computer running until `<date>`, then unplug it and give it back.

If the app and the computer disagree, that's fine: that's what we're checking.

## Handout, round 2: the computer changes the charging current

This time the computer **will change how fast your car charges, pause it, and start it again**, while you watch.
It doesn't touch anything else. If anything looks wrong, press **Off** at the top of Gleanvolt's **Charging plan**
page and tell `<lender>`.

`<If the charger falls back on its own when the computer is gone: "If you unplug the computer, the charger goes back
to <its fallback> within <time>.">` `<Otherwise: "Don't unplug the computer while the car charges: the charger keeps
the last current it was given. If it's unplugged anyway, set <the setting> back to <value> in the app.">`

1. Plug in and sign in as in round 1. Open `<the charger's app>` beside it. Plug the car in.
2. In Gleanvolt, open **Charging plan**, the **Fast (no battery)** tab, and press **Charge at maximum**. Within a
   minute the car should charge at `<current>`. Screenshot the app.
3. A lower current: on **Settings → Car**, set **Maximum current (A)** to `<value>`, press **Save**, then
   **Restart** under **Settings → System**. Within two minutes the app should show the lower current. Screenshot.
4. Press **Off** at the top of **Charging plan**. Within a minute the car should stop charging. Screenshot. Wait
   two minutes: it should stay stopped. Screenshot.
5. Press **Charge at maximum** again. The car should charge again. Screenshot.
6. Press **Off**, set **Maximum current (A)** back to `<original>` (Save, Restart), then unplug the car.
7. Unplug the computer. Then check in `<the charger's app>` that the car can charge normally again, as before the
   test. If not, `<how to allow charging and set its current back in the app>`.
8. Send the screenshots to `<lender>`, with a line on anything that surprised you, and give the computer back.
