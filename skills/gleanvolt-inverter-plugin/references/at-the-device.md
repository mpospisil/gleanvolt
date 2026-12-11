# At the inverter: the rounds

For the **elsewhere** route. The upper part is for you (the agent) and the person lending the computer; the
**handouts** are for the person at the inverter. Fill in the `<…>` and give them their round's handout, as a message
or on paper. Keep the words plain; it's written for someone who isn't technical.

## Before the computer leaves (you and the lender)

- Gleanvolt (1.5 or later; before 1.5 is released, `ghcr.io/mpospisil/gleanvolt:main`), the plugin's image, and the
  export price plugin the friend will use, all running and accepted under **Settings → Plugins**. Set up and
  checked at the lender's place, apart from the inverter's address.
- **Ask whether anything else reads the inverter** (Home Assistant, a monitoring logger, an energy manager). Many
  inverters serve one Modbus client: the friend stops it for the loan, or the plugin's readings and logs will
  mislead. Round 1's handout gets that line, filled in.
- **Battery hold: dry run. Export control: enabled, dry run.** With dry run, the logs say when Gleanvolt *would*
  switch export, which is worth having from round 1.
- The web UI's password is the lender's to give the friend, in person or by their own message: never through you.
- A fixed hostname the friend can type (`http://<hostname>.local:8090`), since you won't know the address their
  router gives it. The computer needs a network cable, or Wi-Fi set up for their network before it leaves.
- Keep the logs: Docker keeps a container's logs until it's recreated, so don't recreate anything until the
  computer is back. If the containers rotate their logs (`logging: max-size` in a compose file), raise the limit
  for the loan so weeks fit. Save them when it's back (`docker logs <container> > <file>`), for Gleanvolt and the
  plugin.
- **Round 2 with both writes:** export on a sunny midday first, the battery hold that evening or night. Keep the
  "switch off `<other reader>`" line in each handout that writes.
- **When the computer is back** from a round with the battery hold, set `BatteryHold__DryRun` back as the lender
  wants it (and `BatteryHold__Enabled`): the friend can't.
- `<date>`: not a fixed day. "When you've done both snapshots", or for round 2 "when export has switched", with
  a latest date the lender can live with.

## When it comes back (you)

Round 1: the snapshots become fixtures (step 7), the screenshots are the reference for step 6, and the logs show
whether the plugin read steadily (errors, reconnects) and what export control would have done. Fix the readings, and
plan round 2 only when both states match the app.

Round 2: the logs and the friend's notes say whether export switched off and came back, and whether the original
limit was back after export control was switched off. If anything didn't, it stays **expected**, and the pull request says why.

---

## Handout, round 1: readings only

Thank you for trying this. Nothing in this round changes anything on your inverter: the computer only reads it.

1. Plug the computer into your router with the network cable, and into power. Wait 5 minutes.
2. Check that **Modbus TCP** is switched on for your inverter's dongle: `<where, from the vendor's manual>`.
   `<If something else reads the inverter: "Switch off <it> until you give the computer back.">`
3. On a phone or computer on your home network, open **http://<hostname>.local:8090** and sign in with the password
   `<lender>` gave you.
4. Go to **Settings → Plugins**, and press **Open** next to the inverter.
5. Under **Find the inverter**, press **Search**. If it doesn't find it, type its address: `<how to find it in their router or app>`.
   Then press **Save and check**. It should say it's connected. **If it doesn't**, take a screenshot of the page,
   send it to `<lender>`, and stop here: there's no point in the next steps.
6. **At night** (the battery not charging, the house using some power): on the same page, under **Register
   snapshot**, press **Download a snapshot**. **At the same moment**, take a screenshot of the **`<manufacturer's
   app>`** page that shows solar, battery, grid and house power, and the battery's percentage.
7. **On a sunny day around midday**, with the battery charging: the same again, a snapshot and a screenshot together.
   `<If the inverter has export control:>` Also take a screenshot of Gleanvolt's **Grid export** page, and one of
   the export limit setting in the app (`<where>`).
8. Send the two snapshot files and the two screenshots to `<lender>`. Note the time of each, if the screenshot
   doesn't show it.
9. Leave the computer running until `<date>`, then unplug it and give it back.

If the app and the computer disagree, that's fine: that's what we're checking.

## Handout, round 2: switching export

This time the computer **will switch your inverter's export to the grid off and on again**, once, while you watch.
It changes `<the export limit setting>` and puts it back when you untick **Enable export control**. Your battery
and your house supply are not touched. If anything looks wrong, untick **Enable export control** on **Grid export**
and tell `<lender>`. Don't unplug the computer to stop it: export would stay as it is, possibly off. If it's
unplugged anyway, set `<the export limit setting>` back to `<original value>` in the app.

**If the plugin's readings changed since round 1,** first do round 1's step 6 or 7 again (a snapshot and a
screenshot together) and send them, before anything below: the readings are checked again before anything is
switched.

Do it on a sunny day when your house is **exporting** (the app shows power going to the grid). Gleanvolt's **Grid
export** page shows the current price; if it says there's no price for now, try again later.

1. Plug in and sign in as in round 1. Open the `<manufacturer's app>` beside it.
2. In Gleanvolt, open **Grid export**. **Enable export control** is ticked; untick **Dry run**.
3. Set the **minimum export price** above the current price shown there (for example `<value>`). Within a minute,
   the app should show export dropping to about **0**. Take a screenshot of the app.
4. Set the minimum back below the current price (for example `<value>`). Within a minute, export should come back.
   Take a screenshot.
5. If `<lender>` agreed to it with you, leave it running like this until `<date>`: it will switch export off by
   itself when the price is below the minimum.
6. **Before you unplug the computer:** on **Grid export**, untick **Enable export control**. In the app, check
   that `<the export limit setting>` is back to `<original value>`. Take a screenshot.
7. Send the screenshots to `<lender>`, with a line on anything that surprised you, and give the computer back.

## Handout, round 2: the battery hold (only if the owner agreed)

Before the computer leaves, the lender sets `BatteryHold__Enabled=true` and `BatteryHold__DryRun=false` on
Gleanvolt and restarts it; that's what makes the switch below appear and work. Leave this part out otherwise.

This time the computer **will stop your home battery from discharging, once, while you watch**, by changing
`<the setting the hold writes>` and putting it back when you untick the box. Do it **in the evening or at night**,
while the battery is powering the house.

1. Sign in, and open the `<manufacturer's app>` beside it.
2. In Gleanvolt, open **Charging plan** and tick **Battery discharge hold**. Within a minute, the app should show the
   battery stop discharging, and the house taking power from the grid instead. Take a screenshot.
3. Untick **Battery discharge hold**. Within a minute, the battery should power the house again, and
   `<the setting>` should be back to `<original value>` in the app. Take a screenshot.
4. If anything looks wrong, untick the box and tell `<lender>`. **Don't unplug the computer while the box is
   ticked:** only the running computer can put `<the setting>` back. If it's already unplugged, plug it back in:
   it puts the setting back when it starts. Or change `<the setting>` back to `<original value>` in the app
   yourself.
