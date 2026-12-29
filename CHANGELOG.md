# Changelog

## 0.7.1.0
- Moodles messages can follow all gear, one particular piece, or the most torn piece. Each of those can show its own status at the same time.
- New `{piece}` placeholder for Moodles messages.
- One default for everyone. Add a role, such as tanks, or a single job to give it its own settings. Role settings you had changed are carried over.
- "Total health lost" can now go up to 300% of your maximum health for each rip.
- New **Jitter** setting: makes the health needed for each rip random.
- New **Remove loose cloth** option, on by default: cloth cut free on every side falls off. Sleeves and trouser legs that were cut through stay.
- Skin, breasts above all, no longer pushes through cloth that isn't torn. It now moves with the clothes covering it, whatever the bust size, body scaling or movement.
- Skin that springs back inside a hole no longer hangs in front of the cloth below it.

## 0.5.0.0
- Renamed from Gear Ripper to Clothing Damage. Settings from the old version are carried over.
- Two game clients on one PC no longer delete each other's torn models.
- Rips now wait until a change of clothes has finished loading, so an old outfit's model can't end up on the new one.
- A piece that couldn't be torn is tried again after any change of clothes.
