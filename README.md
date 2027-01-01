# Clothing Damage

A [Dalamud](https://github.com/goatcorp/Dalamud) plugin for FINAL FANTASY XIV that tears your character's clothes as you take damage. The holes show whichever body mod you have installed, and the damage builds up until the piece is destroyed.

Nothing has to be prepared per outfit. The torn models are made on your PC while you play, from the gear and body you are wearing.

You can also draw tears onto your gear yourself, and sew rips up by hand in a small game. Good seams make your gear harder to rip. If you like, sewing needs thread that you earn with small quests.

> [!IMPORTANT]
> **All of the code in this repository, and this README, was written by Claude, Anthropic's AI model.** The repository's owner came up with the idea, decided how it should behave, and tested it in the game. If you review, reuse or build on this code, please do so with that in mind.

- [Install](#install)
- [Using it](#using-it)
- [How it works](#how-it-works)
- [Limits](#limits)
- [Removing it](#removing-it)
- [For developers](#for-developers)
- [Credits and licence](#credits-and-licence)

## Install

You need [XIVLauncher](https://goatcorp.github.io/) with Dalamud, and [Penumbra](https://github.com/xivdev/Penumbra).

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this link, press **+**, and save:

   ```
   https://raw.githubusercontent.com/SkulledRabbit/FFXIVmods/main/repo.json
   ```

   It holds [all of my plugins](https://github.com/SkulledRabbit/FFXIVmods), and you choose which to install.
3. Type `/xlplugins`, search for **Clothing Damage**, and install it.

Optional:

| Plugin | What it adds |
|---|---|
| Glamourer | Needed for **Layers**. The sync plugins below use it as well, and it helps them notice changes |
| Lightless Sync or Sundouleia | Players you are paired with see your torn gear |
| Moodles | Statuses on your character that describe the damage |

**Installed from this plugin's own link?** That link keeps working, so you don't have to change anything. Just don't add both.

**Coming from Gear Ripper?** That was this plugin's earlier name. Remove it from your dev plugins first, or both will run at once. Your settings are carried over the first time this version starts.

## Using it

`/clothingdamage` opens the settings. To try it without a fight, use the buttons in the **Status** tab.

| Command | What it does |
|---|---|
| `/clothingdamage` | Open or close the settings |
| `/clothingdamage rip [slot] [count]` | Add rips of a random kind |
| `/clothingdamage claw`, `slash` or `hole` `[slot] [count]` | Add one particular kind |
| `/clothingdamage repair` | Repair everything |
| `/clothingdamage report` | Write technical details to `/xllog` |

You can also open it from the server info bar, next to the clock: turn on **Show my gear in the server info bar** in **Settings**, **On screen**. The entry shows all of your gear together, for example "Clothing 82%": the average of everything you're wearing, so losing one of four pieces leaves 75%. With **Clothing shows** it can be the most torn piece instead. Durability is always that of your lowest item. Point at it for a small figure and two numbers for each piece: how much of its clothing is left, and the item's durability. **Based on** decides which of them the entry, the bars and the colours are about, or that it's always the lower one. Pieces turn yellow, then orange and red, and blink once they're destroyed or broken. Gear that is hidden or not worn is see-through on the figure.

The figure can also appear on screen by itself when your gear gets low. Turn on **Show the figure on screen when my gear gets low**, and set how low all of your gear together or any single piece has to be. Drag it where you want it, pull its corner to resize it, then turn on **Click through**. From then on the mouse goes right through it, and it only appears when it should. Hold Ctrl and point at the figure, and the mouse turns into a needle and thread: click a piece to see it in the **Sewing** tab with its first rip chosen. With sewing turned off, it opens the **Status** tab. You can choose other keys and another mouse button, or turn this off.

Slots are `head`, `body`, `hands`, `legs` and `feet`. Up to 20 rips can be added at once.

| Tab | What's in it |
|---|---|
| **Status** | How torn each piece is, buttons to rip and repair, and how many rips are pending and what they're waiting for |
| **Layers** | What shows beneath each piece once it's destroyed |
| **Draw tears** | Tear your gear yourself by drawing on it |
| **Sewing** | Sew rips up in a small game, and remake destroyed gear in a larger one. Only there with **Sew rips up by hand** turned on. With **Requires thread**, your thread and quests are here too |
| **Settings** | Everything else, in groups on the left. The search at the top finds a setting by its name or description |

| Settings | What's in it |
|---|---|
| **When gear rips** | The default for everyone, and roles or jobs with their own settings |
| **How it rips** | Which gear can be torn, kinds of rips, loose cloth, and when a piece is destroyed |
| **Automatic repairs** | What repairs your gear by itself |
| **Sewing rips**, **Remaking gear**, **Thread and quests** | The sewing games and what they cost |
| **On screen** | The entry in the server info bar and the figure on screen |
| **Moodles** | Statuses that follow the damage |
| **Sharing and plugins** | Sharing through sync plugins, and what other plugins may do |

## How it works

```mermaid
flowchart TD
    A[Health or durability drops] --> B[Turned into a number of rips]
    B --> C[A piece of gear is picked for each rip]
    C --> D[Cloth is cut, body is fitted underneath]
    D --> E[Torn model is saved to a file]
    E --> F[Penumbra is told to use that file]
    F --> G[Only that gear slot is reloaded]
    F --> H[Sync plugins share the file]
```

### 1. Deciding when to rip

Every frame, the plugin reads your own current and maximum health. Everyone shares one default. Any role, such as tanks, and any single job can be given settings of its own: a job's own settings come first, then its role's, then the default. There are three modes:

| Mode | When a rip happens |
|---|---|
| **Total health lost** (default) | Each time the damage you've taken adds up to a set share of your maximum health. Healing doesn't lower the count. Up to 300%, which means losing three whole health bars for each step. |
| **Health level reached** | Each time you fall past a mark. At 25%, the marks are 75%, 50%, 25% and 0%. A mark counts once, and again after you heal to full. An option makes it count again as soon as you heal above it. |
| **Item durability** | Each piece follows the durability of its own item. At 8 rips to destroy, a piece at 75% durability has 2 rips. |

The default step is 25% of maximum health. Tanks lose far more health in total, so you may want to add them with a larger one. Crafters and gatherers are left alone unless you turn that off or add them.

- **Jitter** makes the amount random for **Total health lost**. With a step of 200% and a jitter of 50%, each step takes somewhere between 150% and 250%. A new amount is picked after every step. It never goes below 1%.
- A change in **maximum** health, such as food, level sync or a new job, is not treated as damage.
- **Show after** saves rips up and shows them together. Any left over appear when the fight ends.
- **Rips when I die** are added on top of the rips from the damage itself.
- **Healing repairs gear** counts health you actually regain, so overhealing and being raised don't count.
- Damage and durability cause no new rips in PvP areas.

### 2. Choosing what gets torn

Each rip goes to a random worn piece from the slots you've allowed. Head is off by default. Larger pieces are picked more often: body counts four times and legs three times as much as head, hands or feet. Destroyed pieces are skipped.

The kind of rip is random too, weighted by the sliders in **How it rips**. The defaults are 40% holes, 35% slashes and 25% claw marks.

Rips wait until a change of clothes has finished loading. For a moment during a change, the game still shows the old model for the new gear, and tearing that would put the wrong outfit on you.

### 3. Finding the files

The plugin asks Penumbra which model files belong to the gear and which to the body for your character. This is why it works with any body mod: it uses the same default model the game shows for an empty slot. Original game files are read through Dalamud. No mod file is ever changed.

Long gloves, boots and coats make the game hide body parts that belong to other slots, such as forearms or shins. Those parts are collected as well, so a hole in a long boot shows a leg instead of nothing.

Gear is often made for another race or gender than yours. Many gloves, for example, only exist for a male Midlander, and the game reshapes them for everyone else. The body has to go into the same file, so it would be reshaped as well and end up in the wrong place. The plugin therefore finds the body your character really has, and uses the game's own table for these changes to work out the shape that comes out right in the end.

### 4. Placing a rip

A random point is picked on cloth that is still there, favouring cloth visible from the outside. The size comes from **Rips to destroy a piece**. Each rip is made large enough to keep the piece on course to be destroyed after about that many, which also makes up for earlier rips that overlapped.

- **Holes** are one round, ragged opening.
- **Slashes** follow the surface through up to five points, narrow at the ends and wide in the middle.
- **Claw marks** are three to five separate cuts side by side, up to about 30 cm long. They run diagonally downwards, bend slightly, and are pointed at both ends. On small pieces they shrink, and where there's no room they become a slash.

Each rip is stored as a few points with a width, not as a changed model. That makes it possible to take any of them back later.

### 5. Cutting the cloth

1. For any point in space, the plugin can work out how far it is from the edge of the rip. Random noise is added to that distance, which is what makes the edges ragged.
2. Triangles near the edge are split until they are small enough to follow the ragged line.
3. The remaining edges are split exactly where the rip's edge crosses them, and every triangle inside is removed.
4. Tiny scraps that are no longer attached to anything are removed.
5. Larger pieces that were cut free on every side fall off too, as explained below.
6. The cloth around the cut gets an inside surface and a thin rim, so it looks like fabric and not like paper seen from one side. Where an outfit already has its own lining, that is used instead, and nothing is placed where it would come through another layer.

**Remove loose cloth** decides what falls off after each rip:

- Everything that is still connected counts as one piece, even where two meshes of a model only touch at a seam.
- The largest piece of the garment itself always stays.
- Other pieces stay if they go about three quarters of the way around something. That is how a sleeve or trouser leg that was cut through keeps its lower half, while a patch in the middle of four cuts is removed.
- What is left of a separate part, such as a strap or a plate, stays if more than half of it remains or if there is still cloth right beneath it. A last scrap with nothing beneath it is removed.
- Small separate parts, such as buckles and buttons, go when nearly all of the cloth beneath them is gone.

New vertices take on blended positions, texture coordinates, colours and bone weights from their neighbours, so the torn cloth moves and looks like the original.

### 6. Fitting the body underneath

Clothes in this game are often smaller than the body beneath them, which would make skin poke through.

- **Squeeze:** skin that would stick out is moved inwards until it sits 3 mm under the innermost layer of cloth, then smoothed. Skin the outfit already showed never moves, and neither do the open edges where two body parts meet, such as wrists and neck. The same goes for the joints at elbows, knees and shins, because the game hides the body's own forearm or shin when gloves or boots bring theirs, and the two have to meet exactly. In case the other one is made less precisely, the skin also goes on a little beneath it, so nobody can look through the joint.
- **Movement:** skin close beneath cloth takes on the bone weights of that cloth, so both move together. Without this, body sliders, body scaling or movement would push it through.
- **Springing back:** where the cloth over squeezed skin is torn away, the skin returns to its natural shape. Cloth that is still there, such as a strap, keeps holding it, and skin coming out of a hole can't hang in front of the cloth beside it. **Body springs back** sets how easily it lets go.
- **Skin the outfit brings itself** stays as it is if it's from the same body mod as yours, or uses a material of the outfit, such as painted markings. Your body only fills in what is missing, and takes on the outfit's shape where the two meet. Skin from any other body, usually the plain game one, is replaced by yours where the two cover each other. Just past the end of either one, the outfit's own stays, so there is always skin where there was some before.
- **Hidden skin** is removed. For each point, 17 lines are sent outwards. If cloth blocks all of them, nobody can see that skin.

**Sleeves in gloves and trousers in boots.** The game hides the part of a sleeve or trouser leg that is inside long gloves or boots, because the two were never made to fit. Once the gloves or boots are torn, the plugin has the game show it again, and changes your top or trousers to match:

- The hidden part is moved inwards until it's beneath the innermost layer of the glove or boot, layer by layer, so a strap stays outside the sleeve and the sleeve outside the arm. The part above stays as it is.
- It keeps its own rips, dyes and materials, because it's still part of your top or trousers.
- The gloves or boots no longer bring an arm or leg themselves.

All of this is undone when the gloves or boots are destroyed or repaired, or when the top or trousers are destroyed. If there is no cloth inside, you see your body.

### 7. Staying within the game's limits

A mesh can have at most 65,535 vertices, and every rip adds some. When a mesh gets too detailed, nearby rips are replaced by one larger rip that covers them, starting with those that waste the least cloth. Rips on the front and the back are never joined. Merged rips still count and heal one by one.

### 8. Destroying a piece

**Gear is destroyed by** in **How it rips** decides what destroys a piece, and what its percentage shows:

| Choice | A piece is destroyed | The percentage |
|---|---|---|
| **Number of rips** (default) | After **Rips to destroy a piece** | Counts down to 0%. Every rip counts the same. Tears you draw yourself don't count, unless hardly any cloth is left. With 60 rips to destroy a piece, 3 rips leave 95% |
| **Cloth torn away** | When less than **Destroyed when** is left (25% by default), or when it has had clearly more rips than it should need | The share of cloth that is left. Large holes count for more, and cuts and claw marks hardly change it |

With item durability, a piece is always destroyed when it reaches the set number of rips, too. The default body model then takes its place.

**Fewer rips for smaller gear** makes that number depend on the piece, so that a few straps don't take as many as a robe. The plugin divides the space around the gear into cubes of 2 cm and counts those with cloth in them. That gives the area the piece covers, and unlike adding up all triangles, it doesn't count linings and thick armour several times. A piece of 1.4 square metres or more, such as a long coat, takes the full number. Smaller ones take fewer: `number × (area ÷ 1.4) ^ 0.75`, but at least 3.

| Example | Covers about | Out of 60 | Out of 100 |
|---|---|---|---|
| Long coat | 1.2 m² | 53 | 89 |
| Shirt or trousers | 0.55 m² | 30 | 50 |
| Boots | 0.25 m² | 16 | 27 |
| Gloves | 0.12 m² | 10 | 16 |
| A few straps | 0.04 m² | 4 | 7 |

**When gear rips** shows the numbers for what you're wearing. Rips are sized to match, so they look about the same on small and large gear.

Each set of gear also has rules about what it hides, such as a helmet hiding your hair. Destroyed gear gets the rules of ordinary clothes that hide nothing. Torn helmets keep their own rules except for the ones that hide your head, and torn gloves and boots all except those that hide sleeves and trouser legs.

**Layers.** Normally, a destroyed piece leaves your small clothes. With **Use layers** in the **Layers** tab, you choose what comes first instead, for example boots, then socks, then small clothes. Each of the five slots has its own list, as long as you like.

- The last one in the list always stays on. At first that's **Small clothes**, which is a layer like any other: give it mods, or choose an item instead, such as a swimsuit. There is nothing to rip on small clothes, so they only make sense at the end.
- A layer is any item for that slot, with its dyes and any number of Penumbra mods. Only mods that change the slot are listed. Click one of the items a mod changes, and the layer wears it.
- Options of a mod stay as they are in Penumbra unless you choose something else for the layer.
- **Try on** shows a layer right away. It comes off again when you leave the tab.
- All layers above the last one are ripped and sewn up like any other gear.
- Repairing the piece puts it back on, and the layers beneath it are whole again.
- Remaking goes up one layer at a time. With boots, socks and small clothes, you remake the socks first and then the boots. Turn off **One layer at a time** in **Remaking gear** to get the boots back right away. Healing that repairs your gear takes the same way.
- With item durability, all layers share it. With boots, socks and small clothes, the boots are gone at 50% and the socks at 0%.
- **Holes show the next layer.** From the first rip on, its model is built into the torn gear, with the body beneath it. The layer is always whole and can't be ripped until everything above it is destroyed. Because it's whole, it also shows where the gear leaves skin bare or ends sooner, such as a tall sock above a boot. Until the gear is gone, a layer has its undyed colours, because the game dyes everything in a slot the same.
- The percentages in the info bar count all layers together.

Glamourer puts the items on, so it has to be installed. If you change gear or job, you get the new gear as usual, and the layer is back once you wear the torn piece again. Mods are turned on with Penumbra's temporary settings, which don't change yours and are taken back afterwards. They apply to your whole character during that time, so a mod that also changes other gear changes that too.

### 9. Showing it in game

The torn model is saved to a file, and Penumbra is told to use it through a **temporary mod**. That's a feature of Penumbra for other plugins. It isn't saved, doesn't change your mod settings, and is gone when the plugin or the game closes.

Then only the torn gear slot is loaded again. All of your gear is loaded again when the rules for what it hides change, such as when a piece is destroyed or gloves are torn for the first time. The old model stays visible until the new one is ready, so your character doesn't blink. If the game doesn't show the new model after about 240 frames, a full redraw is used, but never in combat.

Cutting and fitting run in the background to keep the game smooth.

### 10. Repairing

Gear can be repaired when you change zone (on by default), enter a town, enter an outpost, repair the item, die, log out, or some time after combat, and by hand at any time. Healing can take back one rip at a time.

Rips are always applied to the untouched original, so a healed piece looks exactly as it did before. Taking torn gear off doesn't repair it. In durability mode, only repairing the item, or the button and command, fixes a piece. Because the item is still damaged, a piece repaired as a whole tears again right away. Single rips you mend, sew or draw do stay that way until the item is repaired.

**Torn gear stays torn** when you log out or close the game. For each character, the plugin saves the rips, how strong the seams are and which rips are already paid for with thread. About two seconds after you log in, the same holes are cut again. It also notices if an item was repaired in the meantime. Turn on **When I log out or close the game** to start fresh every time instead.

With **When I repair the item**, this also works for gear you're not wearing, such as the set of another job. The plugin remembers which item each torn piece belongs to, and looks for it in your armoury chest and inventory. If you have the same item twice, both have to be repaired. Gear in a retainer or saddlebag is only noticed once you take it out.

Items you repair yourself go up to 199% durability, and the game won't repair them again until they're below 100%. So that torn gear doesn't have to wait for that, a **Repair rips** button appears next to the game's repair window when a torn piece is at 100% or more, worn or not. It only repairs the rips and doesn't use any dark matter or gil. **Items at 100% or more** in **Automatic repairs** can also do it as soon as the window opens, or turn it off.

Towns and outposts are both places where you get rested experience, which the game calls sanctuaries. It also marks what every zone is for: a sanctuary in the open world is an outpost, and any other, such as a city, an inn or a housing area, is a town. Revenant's Toll is therefore an outpost, because it's part of Mor Dhona.

### 11. Sharing with other players

This plugin sends nothing over the internet itself. Lightless Sync and Sundouleia share files they find in Penumbra's mod folder, so the torn models are kept there, in a folder called `ClothingDamage Files`. Penumbra may list it as **Clothing Damage (torn gear)**. There is nothing in it to enable.

- Players see it if you're paired with them in one of those plugins. They don't need this one.
- Every update uploads the changed pieces again, so there are 30 seconds between updates. You can set 10 to 180 seconds in **Sharing and plugins**, or turn sharing off. Rips that happen in between appear together at the next update, for you as well. Rips you add or sew up by hand don't wait for this.
- Files are deleted once they've been unused for a few minutes, or when the plugin next starts. File names tell game clients apart, so running two characters on one PC is fine.

### 12. Moodles

If you turn it on, statuses show how torn your gear is. For each message you choose what it follows and from how much damage it shows:

| Follows | Shows |
|---|---|
| **All gear together** | The average of the pieces you've allowed to be torn |
| **Head, Body, Hands, Legs** or **Feet** | That piece alone |
| **Most torn piece** | Whichever piece is worst off |

Each of these can show one status at a time: the message with the highest percentage reached. So "top half torn" and "feet destroyed" can both be up at once, next to one for your gear as a whole. 50% is halfway to destroyed, and 100% is only reached once the gear is really destroyed.

In titles and texts, `{torn}` is the percentage, `{rips}` the number of rips, `{piece}` the piece the message follows, and `{destroyed}` a list of everything that is gone.

Moodles tells statuses apart by an ID and replaces one that has the same ID, so everything that can be followed has its own.

### 13. The picture of your gear

**Draw tears** and **Sewing** show the models you are wearing, drawn by the plugin itself. The colours are made up, one for each slot, because the game's own materials would be far more work to draw. It isn't your character in the game, so it stands still and has no head.

- It's only drawn again when you turn it or something changes, in the background, and less sharply while it moves if your PC would be too slow otherwise.
- Every pixel remembers which spot on the gear it shows. That is how clicking finds a rip, and how a line you draw ends up in the right place on the real model.
- Gear made for another race is reshaped the way the game does it, so the pieces fit together.

### 14. Drawing tears

A line drawn on the picture is turned into the same kind of rip as any other: points on the cloth with a width. Slashes and claws are pointed at both ends, holes are as wide as the brush. The piece where the line starts is the one that is torn. You can draw several and tear them in one go, which shares them only once.

Rips drawn by hand don't count towards the number that destroys a piece. Only the cloth that is left does.

### 15. Sewing

It's off until you turn it on. Choose a rip in the picture, and it's laid out flat in its real shape with a mark for every stitch. Click the marks in order, from side to side, while the cloth sways a little more with each stitch. The clock starts with your first stitch.

- Each stitch is worth up to 100 points, depending on how close it is to the middle of its mark. Missing the ring by a lot pricks your finger, which costs 5 points. Stitches you had no time for count as 0.
- The rip is closed whatever the result. Stopping early leaves it open.
- 45 points change nothing. From 95, the seam makes the piece as strong as **Best seam** allows (50% by default), and the closer to 0, the weaker, down to **Worst seam** (25%).
- **Easy sewing** has larger marks, fewer stitches and no clock, and the cloth holds still.

A piece's strength is the average of its last four seams. A piece that is 50% stronger needs 50% more damage for each rip, and the other pieces are ripped as often as before. With **Health level reached**, the marks can't move, so some are skipped instead. With item durability, the piece follows its durability more slowly.

Good seams last until the piece is destroyed. Repairing the whole piece only takes away bad ones. None of this changes the item itself: its real durability stays as it is.

**Sew a random rip** picks one for you and starts right away.

**Remaking destroyed gear.** A destroyed piece has nothing left to sew up, so it has to be made again in a harder game:

1. **Lay it out.** The piece is cut into 5 to 8 parts that lie around the table. Drag each one to where it belongs on the outline, and turn it with the mouse wheel or a right click.
2. **Sew it.** This works like a sewing machine: the needle stays where it is and pulls the cloth through at an even speed, and you turn the cloth to keep the line beneath the needle. Each line runs over several seams, with corners in between. Stop and turn there, just like with real cloth.

| To | Mouse | Keys |
|---|---|---|
| Sew | Hold the left button, or click once to start and once to stop with **Click to start and stop** | Space |
| Turn the cloth | Drag it around the needle while sewing | A and D, or the left and right arrows |
| Turn without sewing | Drag with the right button, or use the wheel | A and D without Space |

While the sewing tab is in front and you're at this step, the plugin keeps those keys from the game, so your character doesn't jump or walk off.

A stitch on the line is worth 100 points, and fewer the further off it is. If you lose the line altogether, that line starts over while the clock keeps running. One clock runs for everything from the first part you pick up.

Your result is the average of all seams, and counts for the piece's strength like any other seam. Seams below 35 points don't hold, and each of those leaves one rip open, up to a third of the rips the piece had. However badly it goes, you always get the piece back, unless you set **Falls apart below**. **Easy sewing** starts with every part the right way round, shows where they go, sews more slowly, helps around curves, forgives more, and has no clock. To sew destroyed gear rip by rip instead, turn off **Remake destroyed gear**.

**Remaking gear** in the settings has the rules for it:

| Setting | At first | What it does |
|---|---|---|
| **One layer at a time** | On | Only with **Use layers**. Turned off, remaking once brings the gear itself back |
| **Where** | Towns and outposts | Anywhere, towns and outposts, towns only, or only in an inn room, house or barracks |
| **Not while fighting**, **Not during duties** | On | Leaving the right place or starting a fight ends the game. Going on later doesn't cost more thread |
| **Rest in between** | None | Up to 3 hours until you can remake another piece or layer |
| **Thread for a piece** | 3 | Only with **Requires thread** |
| **Falls apart below** | Never | With a worse result than this, the piece stays destroyed and the thread is lost |
| **Sewing speed**, **Time limit** | 100% | How hard it is |

Sewing up single rips works anywhere.

### 16. Thread and quests

With **Requires thread** on, sewing uses up thread. One thread is good for every rip a piece has at that moment, or only for a single rip if you prefer. It's used with your first stitch, and stopping halfway doesn't cost another one.

Remaking a destroyed piece uses 3 threads, however many rips it has, because that number depends on your settings. You can change it with **Thread for a piece**. It's used when you pick up the first part. Trying again is free, and so is sewing the rips that stay open.

Three quests are on offer at a time, and all of them count at once. A finished one is replaced by another. You can swap a quest for a different one twice a day, and turn off kinds you don't like. Swaps come back at the game's daily reset (15:00 UTC), and every quest you finish gives one back, up to the limit. The limit can be set from 0 to 10.

| Quest | Reward | How it's noticed |
|---|---|---|
| Go to a place | 1 | You're within 20 yalms of a spot from the game's sightseeing log. Only zones you can teleport to are picked, and **Map** sets a flag |
| Defeat 10 to 20 enemies | 1 | Something on your enemy list dies |
| Complete a FATE | 2 | You were in its area before it reached 100%, and were still near when it did |
| Finish any dungeon | 3 | The game says the duty is complete. From level 16 |
| Finish any trial or raid | 3 | The same. From level 50 |

**Quest rewards** multiplies all of them. You start with 3 threads.

**Repairing items fills up to** a number you choose, 3 by default: repairing worn gear at a mender or with dark matter raises your thread to that. If you already have more, it stays as it is.

Thread and quests are saved with the settings, so all of your characters share them. Everything is only read from the game, on your PC. No quest is sent anywhere, and nothing is given to you in the game itself.

### What it reads and writes

| Reads | Writes |
|---|---|
| Your character's health, job, race, skeleton, worn gear and item durability. With thread turned on, also where you are, enemies fighting you, FATEs around you, finished duties and unlocked aetherytes | Torn models in Penumbra's mod folder, or in its own settings folder with sharing off |
| Whether you're in combat, PvP or a sanctuary | Its settings, and for each character what is torn |
| Space, A, D and the arrow keys while you sew parts together | The same keys, which the game sees as not pressed during that time |
| Gear and body model files, and with layers your Glamourer look and your list of mods | Temporary Penumbra changes, the items of your layers in Glamourer, and Moodles statuses if enabled |

It makes no web requests, sends nothing to the game's servers and presses no buttons for you.

## Limits

- **Big game patches break it for a while.** It has to be checked and rebuilt when Dalamud moves to a new API level.
- **Penumbra needs a collection** for your character. The empty collection can't be used.
- **Changing mods while torn:** if you change the mod of an outfit that is already torn, repair the piece to pick up the new version.
- **Gloves that aren't torn keep their own arm.** If they bring one, it's the plain game skin, and it can look a little different from your body mod where the sleeve above is torn.
- **Extras on the body**, such as piercings with their own material, aren't shown in the holes. Only the main skin is.
- **Torn gear is heavier** than normal gear. Players whose sync plugin limits heavy characters may see you paused.
- **In a shared fight**, others may only see the damage after it ends, because sync plugins can wait until combat is over.
- **A few models can't be torn.** The Status tab says why.
- **Quests** only make progress while the plugin is running with **Requires thread** on.

Third-party tools are against the game's terms of service. Use this at your own risk.

If something looks wrong, press **Copy report** in the Status tab and include the text in an issue. It contains gear numbers, file names and plugin versions, but not your character's name.

## Removing it

1. Uninstall it in `/xlplugins`. Your gear goes back to normal.
2. Delete **Clothing Damage (torn gear)** in Penumbra, or the folder `ClothingDamage Files` in your mod folder.

## For developers

### Using it from another plugin

Everything goes through Dalamud's IPC and only uses types that come with .NET. Slots are `0` to `4` for head, body, hands, legs and feet. Calls work from any thread. Those that change something return whether the request was accepted, and it then happens a moment later. They return `false` if the player turned off **Let other plugins tear and repair my gear**.

| Name | Type | What it does |
|---|---|---|
| `ClothingDamage.ApiVersion` | `Func<(int Major, int Minor)>` | The major number changes when something here breaks |
| `ClothingDamage.IsAllowed` | `Func<bool>` | Whether the player allows changes |
| `ClothingDamage.GetPiece` | `Func<int slot, (bool Worn, int Rips, float Left, bool Destroyed, float Strength)>` | `Left` is the share of cloth from 0 to 1. `Strength` is 1 without sewing |
| `ClothingDamage.GetRips` | `Func<int slot, List<List<(Vector3 Point, Vector3 Normal, float Radius)>>>` | The points of every rip, in metres, on the gear's own model |
| `ClothingDamage.AddRips` | `Func<int slot, int count, int style, bool>` | Random rips, up to 20. Slot `-1` picks by itself. Style is `0` hole, `1` slash, `2` claws, or `-1` for any |
| `ClothingDamage.AddRip` | `Func<int slot, List<List<(Vector3, Vector3, float)>> cuts, float ragged, bool>` | Exactly this rip, made of one or more cuts. `ragged` is 0 to 1 |
| `ClothingDamage.MendRips` | `Func<int slot, int count, bool>` | Take back random rips. Slot `-1` means any piece |
| `ClothingDamage.SewRip` | `Func<int slot, int index, float bonus, bool>` | Close one rip from `GetRips` and change the strength: `0.5` is 50% harder to rip, `-0.25` is 25% easier. Enough to bring a sewing game of your own |
| `ClothingDamage.Repair` | `Func<int slot, bool>` | Repair a piece, or everything with `-1` |
| `ClothingDamage.GetThread` | `Func<int>` | How much thread the player has. Since 1.1 |
| `ClothingDamage.AddThread` | `Func<int amount, bool>` | Give thread, or take it with a negative number. Since 1.1 |
| `ClothingDamage.Changed` | `Action<int slot>` (message) | A piece was torn, repaired or changed |

```csharp
pluginInterface.GetIpcSubscriber<int, int, int, bool>("ClothingDamage.AddRips").InvokeFunc(1, 1, 2); // claw marks on the body
```

### Building

Building needs the .NET 10 SDK and a Dalamud installation:

```
dotnet build ClothingDamage -c Release
```

On other systems, add `-p:DalamudLibPath=/path/to/dalamud/` with the slash at the end.

| File | Contents |
|---|---|
| `Plugin.cs`, `SettingsWindow.cs`, `SettingsPages.cs`, `Config.cs` | Start-up, commands, settings |
| `SewingTab.cs`, `TearTab.cs`, `Figure.cs`, `Style.cs` | The sewing and drawing tabs, the picture in them, the look of the window |
| `Errands.cs`, `Core/Quests.cs` | Thread, and the quests that earn it |
| `InfoBar.cs`, `OnScreen.cs`, `Needle.cs`, `Core/Person.cs`, `Core/Doll.cs` | The entry in the server info bar, its panel, and the figure on screen |
| `Core/Size.cs` | How much a piece of gear covers |
| `Pedal.cs` | The keys for sewing |
| `RepairButton.cs` | The button next to the game's repair window |
| `Layers.cs`, `LayersTab.cs`, `Dresser.cs`, `Core/Layer.cs` | Layers: when they show, choosing them, and asking Glamourer and Penumbra to put them on |
| `Ipc.cs` | What other plugins can ask for |
| `Destroyer.cs` | Turns damage into rips and keeps the character up to date |
| `Game.cs`, `Moodles.cs` | Everything that talks to the game and to other plugins |
| `Store.cs` | Where torn models are kept and when they are deleted |
| `Statuses.cs` | Which Moodles statuses fit the damage |
| `Core/Health.cs` | The three modes and saving up rips |
| `Core/Tear.cs`, `Core/Merge.cs` | Rip shapes, cutting, merging |
| `Core/View.cs` | Drawing the picture of the gear, and finding what was clicked |
| `Core/Stroke.cs` | Turning drawn lines into rips |
| `Core/Sewing.cs`, `Core/Remake.cs`, `Core/RemakeRules.cs` | The two sewing games, and how strong seams are |
| `Core/UnderGear.cs`, `Core/Cover.cs` | Showing a layer through the holes |
| `Core/Memory.cs` | Saving torn gear for the next time |
| `Core/Loose.cs` | Finding cloth that would fall off |
| `Core/Body.cs`, `Core/Garment.cs` | Fitting the body, putting a torn piece together |
| `Core/Reshape.cs`, `Core/Joint.cs` | Converting the body between races, closing gaps at elbows and knees |
| `Core/Tuck.cs` | Tucking sleeves into gloves and trousers into boots |
| `Core/Mdl.cs`, `Core/Geometry.cs` | Reading and writing models, geometry helpers |
| `Core/Sanctuary.cs` | Telling towns and outposts apart |
| `Core/Penumbra.cs` | The rules for what gear hides |

**To release a new version**, raise `<Version>` in `ClothingDamage/ClothingDamage.csproj`, add a section with the same number to `CHANGELOG.md`, and push. The workflow in `.github/workflows/release.yml` builds it, creates the release, and updates `repo.json`. Players then get the update in the plugin installer.

## Credits and licence

- Code and documentation written by **Claude** (Anthropic).
- [Dalamud](https://github.com/goatcorp/Dalamud), [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs) and [Lumina](https://github.com/NotAdam/Lumina), which it is built on.
- [Penumbra](https://github.com/xivdev/Penumbra), which makes changing models possible. Its source was used to learn the formats for gear rules and race shapes, and to check the models this plugin writes.
- [Meddle](https://github.com/PassiveModding/Meddle), whose source was used to learn how race shapes apply to extra bones.

Licensed under the [GNU AGPL v3](LICENSE). This project isn't affiliated with Square Enix, Anthropic, or the plugins named here.

FINAL FANTASY is a registered trademark of Square Enix Holdings Co., Ltd.
