# The price source worksheet

Fill in one table per source the plugin reads; a plugin that reads import and export from two places has two. Every
row gets an answer **and how you checked it**: a link to the document, an answer you saw from the API, or the
user's bill. "Probably" isn't an answer. Copy the finished worksheet into the pull request's description.

| Question | Answer | How checked |
|---|---|---|
| Who publishes it, and the URL the plugin reads | | |
| The page it publishes **for people** (what step 6 compares with) | | |
| Token or key needed? How does the owner get one, and is it free? | | |
| Terms of use: is reuse allowed without a paid account? The attribution required | | |
| Slot length (15 min, 1 hour), and whether import and export differ | | |
| The time zone of its days, and how its times are written (local with offset, UTC) | | |
| Units and currency (per **MWh** or per kWh? which currency?) | | |
| Zones or regions, and which one the owner is in | | |
| When **tomorrow's import** price is published (local time) | | |
| When the **export** price is published: ahead (when?), or only after the fact | | |
| Does the price include **taxes** (VAT, electricity tax)? | | |
| Does it include **distribution**, network tolls or charges? (decides the import pattern) | | |
| Can the export price be **negative**? Any monthly cap or netting? | | |
| Rate limits, and how it answers when they're hit | | |
| How far back it serves history (for the hard days' fixtures) | | |

## An example: Spotovky

| Question | Answer | How checked |
|---|---|---|
| Who publishes it, and the URL the plugin reads | spotovky.cz, an aggregator of OTE-ČR's day-ahead prices; its JSON API | its API documentation, and answers read |
| The page it publishes for people | spotovky.cz's day page | opened |
| Token or key needed? | No | answers read without one |
| Terms of use | Free service, no guarantee of availability; OTE-ČR credited | its site; the README says so |
| Slot length | 15 minutes, the same for import and export | answers read |
| The time zone of its days | Prague | answers read |
| Units and currency | CZK/kWh without VAT; EUR/MWh | answers read |
| Zones or regions | One (the Czech bidding zone) | OTE-ČR |
| When tomorrow's import price is published | From about 13:05 Prague time; again after ČNB's final rate at 15:00 | answers read through an afternoon |
| When the export price is published | The same spot price, ahead | as above |
| Does the price include taxes? | No | its documentation |
| Does it include distribution? | No: **before distribution** pattern, the owner enters their distribution | the owner's bill |
| Can the export price be negative? | Yes; the supplier's fee applies on top, no floor | the owner's contract |
| Rate limits | Cached for 5 minutes; 429 when exceeded | its documentation |
| How far back it serves history | Past days by date | answers read |
