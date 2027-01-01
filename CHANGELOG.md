# Changelog

## 0.11.12.0
- Fixed: with layers, the body could come through the layer beneath a large hole, mostly if that layer's own model shows some skin.
- Fixed: scraps of a layer poked through parts of the gear that weren't torn.

## 0.11.11.0
- **Open the window from the figure on screen.** Hold Ctrl and the mouse turns into a needle and thread. Click a piece to see it in the **Sewing** tab with its first rip chosen, or to open the **Status** tab if sewing is off. Works even with **Click through** on. Choose the keys and the mouse button in **Settings**, **On screen**, or turn it off.
- **Gear is destroyed by** is a new setting in **How it rips**. With **Number of rips**, the new default, every rip counts the same, and the percentage of a piece counts down to 0%. **Cloth torn away** is how it was before: the percentage is the share of cloth left, and **Destroyed when** sets when the piece is gone.
- Fixed: on outfits that show some skin of their own, such as at the neckline, a fuller body could come through the cloth around it after any rip.

## 0.11.7.0
- **Seconds between updates** for sync plugins is now 30 at first, and can be set from 10 to 180. If you still had the old 3 seconds, it changes to 30. Turn sharing off to see rips right away.

## 0.11.6.0
- **Layers.** Choose what shows when a piece is destroyed, for example boots, then socks, then small clothes. Every layer has its own item, dyes and mods, and can be ripped as well. The last one stays on, and it doesn't have to be small clothes. Holes in a piece already show the layer beneath it. Remaking brings them back one at a time, from the bottom up. Needs Glamourer.
- **Server info bar.** Turn on **Show my gear in the server info bar** for an entry with the condition of all your gear together, or of the most torn piece. Click it to open the window.
- Point at the entry for a small figure and the condition of every piece. You choose what the entry and the colours follow: how much clothing is left, item durability, or whichever is lower.
- **Figure on screen.** The figure can also appear on screen by itself when all of your gear, or any single piece, gets below a percentage you set. Place and resize it, then turn on **Click through**.
- **Repair rips above 100% durability.** Items you repaired yourself can be at up to 199%, and the game won't repair them again until they're below 100%. If only repairing the item fixes your gear, a button next to the game's repair window now repairs the rips of such pieces.
- **Remake destroyed gear.** A destroyed piece can no longer be sewn rip by rip. Lay out its parts on the table, then sew them like on a sewing machine: the needle stays in place, and you turn the cloth beneath it with the mouse or with Space, A and D. Seams that don't hold come back as rips. It uses 3 threads if you need thread, and you can change that or turn the game off. At first it only works in towns and outposts. You choose where and when it's possible, how hard it is, and whether a poor result can fail.
- **Torn gear stays torn** when you log out or close the game, for each character. Turn on **When I log out or close the game** if you'd rather start fresh.
- **When I repair the item** also works for torn gear you're not wearing, such as the set of another job, as long as it's in your armoury chest or inventory.
- **New settings.** They now have one tab with groups, explanations and a search.
- **Fewer rips for smaller gear.** Turn it on in **When gear rips**, and the number of rips that destroys a piece depends on how much the piece covers. A robe takes all of them, a few straps only a handful.
- **Rips to destroy a piece** goes up to 100, and gear lasts closer to the number you set when that number is high.

## 0.9.4.0
- Fixed: on outfits that include a body of their own, strips of it could disappear after any rip where two models meet, such as at the waist and legs.
- Fixed: nail shapes and other options switched off in Penumbra could turn up on torn gear.
- Fixed: outfits built on the same body mod as yours keep the body they bring. Before, parts of it were swapped for yours, which left steps and holes if the two were shaped a little differently.
- Fixed: outfits that bring skin with a material of their own had that skin torn like cloth.
- The picture of your gear leaves out the parts of arms and legs that the game hides.
- The report lists which materials count as cloth and which as skin.

## 0.9.2.0
- **Sewing.** Turn on **Sew rips up by hand** in **Gear and repair** for a new tab with a small sewing game. A good seam makes the piece harder to rip from then on, and a poor one easier.
- **Thread and quests.** Optional: sewing can use up thread. You earn it with small quests, such as finishing a duty, visiting a place, defeating enemies or completing a FATE. Repairing your items can fill it up again. Quests can be swapped twice a day, and finishing one gives a swap back.
- **Draw tears.** A new tab where you draw slashes, claw marks and holes onto your gear yourself.
- Both show a picture of the gear you're wearing, torn as it is now, that you can turn and zoom. Look at everything or one piece, and turn the outlines around rips on or off.
- New look for the whole window.
- Other plugins can tear, mend and sew your gear, and see how torn it is. You can turn that off.
- **Mend one rip** now takes back any random rip instead of the newest one of a random piece.
- With item durability, rips you add or mend by hand now stay that way until you repair the item. **Repair everything** still only lasts until the next check.
- Fixed: one end of each claw mark was cut off instead of pointed.

## 0.8.2.0
- Fixed: on outfits with a lining or several layers, an inner layer came through the outer one in blocky patches around rips.

## 0.8.1.0
- "When I enter a sanctuary" is now two settings: one for towns and one for outposts in the field. If it was on, both are on.

## 0.8.0.0
- Torn gloves show the sleeves of your top inside them, and torn boots show your trouser legs, with the rips those have. Skin only shows where both are torn. Sleeves no longer appear out of nowhere once the gloves are destroyed.
- Moodles messages can follow all gear, one particular piece, or the most torn piece. Each of those can show its own status at the same time.
- New `{piece}` placeholder for Moodles messages.
- One default for everyone. Add a role, such as tanks, or a single job to give it its own settings. Role settings you had changed are carried over.
- "Total health lost" can now go up to 300% of your maximum health for each rip.
- New **Jitter** setting: makes the health needed for each rip random.
- New **Remove loose cloth** option, on by default: cloth cut free on every side falls off. Sleeves and trouser legs that were cut through stay.
- The body no longer pushes through cloth that isn't torn. It now moves with the clothes covering it, whatever the body sliders, body scaling or movement.
- Torn gloves, boots and other gear made for another race or gender now show your installed body, converted to fit, instead of a plain one that didn't line up.
- No more gap in the arm or leg where long gloves or boots bring their own skin.
- The Status tab shows how many rips are pending and what they're waiting for. Rips from the buttons and commands no longer wait for the pause between shared updates.
- Skin that springs back inside a hole no longer hangs in front of the cloth below it.

## 0.5.0.0
- Renamed from Gear Ripper to Clothing Damage. Settings from the old version are carried over.
- Two game clients on one PC no longer delete each other's torn models.
- Rips now wait until a change of clothes has finished loading, so an old outfit's model can't end up on the new one.
- A piece that couldn't be torn is tried again after any change of clothes.
