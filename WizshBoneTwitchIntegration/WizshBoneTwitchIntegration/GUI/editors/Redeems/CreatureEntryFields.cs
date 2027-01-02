using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Helpers;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// The per-creature field rows and list-row label shared by every step-2 form that edits a
    /// <see cref="CreatureData"/> in an <see cref="EntryListEditor{TEntry}"/> card
    /// (<see cref="SpawnCreatureForm"/>, <see cref="SurpriseChestForm"/>), so both stay identical.
    /// The rows are split over four tabs (<see cref="TabNames"/>): General, Appearance (color, size,
    /// equipment), Behavior and Spawn.
    /// </summary>
    internal static class CreatureEntryFields
    {
        // What the color rows show for a creature without a color of its own.
        private const string DefaultColor = "#ffffff";

        public static readonly string[] TabNames = { "General", "Appearance", "Behavior", "Spawn" };

        // SpawnPositionType.Undefined is a "not set" marker, not a real choice, so it isn't listed.
        private static readonly List<DropdownOption> PositionOptions = new List<DropdownOption>
        {
            new DropdownOption(SpawnPositionType.InFrontOfPlayer, "In front of player"),
            new DropdownOption(SpawnPositionType.OnPlayer, "On player"),
            new DropdownOption(SpawnPositionType.Random, "Random"),
            new DropdownOption(SpawnPositionType.RandomBehind, "Random behind"),
            new DropdownOption(SpawnPositionType.RandomFlying, "Random flying"),
            new DropdownOption(SpawnPositionType.WorldPosition, "World position"),
        };

        // The values are what CreatureGearHelper's removeEquipment parser accepts: ItemType names plus
        // "Weapon" and "All".
        private static readonly List<DropdownOption> RemoveEquipmentOptions = new List<DropdownOption>
        {
            new DropdownOption("Shield", "Shield"),
            new DropdownOption("Helmet", "Helmet"),
            new DropdownOption("Chest", "Chest armor"),
            new DropdownOption("Legs", "Leg armor"),
            new DropdownOption("Shoulder", "Cape"),
            new DropdownOption("Utility", "Utility item"),
            new DropdownOption("Trinket", "Trinket"),
            new DropdownOption("Weapon", "All weapons (incl. natural attacks)"),
            new DropdownOption("All", "Everything"),
        };

        /// <summary>Left-list row text for a creature entry: "Neck x3", or "New creature" until a prefab is picked.</summary>
        public static string Label(CreatureData creature)
        {
            if (string.IsNullOrEmpty(creature.prefabName))
                return "New creature";

            string name = RedeemPrefabCatalog.GetCreatureDisplayName(creature.prefabName);
            return $"{name} x{creature.amount}";
        }

        /// <summary>
        /// Builds the creature's tabbed field rows into the entry card <paramref name="cardRoot"/>
        /// (already cleared by the caller): opts the card into <paramref name="list"/>'s tab strip,
        /// lays each tab's rows into its own root and reports every tab's height back to the list.
        /// <paramref name="onLabelChanged"/> runs when Prefab or Amount changes, since both appear in
        /// <see cref="Label"/>. <paramref name="allowDropsDefault"/> is only what the Allow drops reset
        /// button restores; the toggle's value itself comes from the entry. <paramref name="generalHead"/>
        /// lets a form put its own rows at the top of the General tab (e.g. SurpriseChest's Loot type).
        /// <paramref name="getCreature"/> gives an entry's creature, or null when it has none: those
        /// entries are skipped by the All buttons. Prefab name has no All button, since it would make
        /// every entry the same creature. <paramref name="amountToAll"/> replaces Amount's All button
        /// action for a list whose other entries have an amount too (SurpriseChest's items).
        /// </summary>
        public static void BuildTabbed<TEntry>(EntryListEditor<TEntry> list, GameObject cardRoot, CreatureData creature,
            Func<TEntry, CreatureData> getCreature, Action onLabelChanged, bool allowDropsDefault = false, Action<Step2RowLayout> generalHead = null,
            Action amountToAll = null)
            where TEntry : CloneableData, new()
        {
            GameObject[] roots = list.BuildTabs(cardRoot, TabNames);
            var layouts = new Step2RowLayout[roots.Length];
            var rows = new EntrySettingRows<CreatureData>[roots.Length];

            for (int i = 0; i < roots.Length; i++)
            {
                layouts[i] = new Step2RowLayout(roots[i], list.CardContentTopY, list.CardContentWidth);
                rows[i] = list.Rows(layouts[i], creature, getCreature);
            }

            Toggle commandable = null;
            Action refreshEquipItems = null;

            generalHead?.Invoke(layouts[0]);
            BuildGeneralTab(layouts[0], rows[0], creature, onLabelChanged, allowDropsDefault, onPrefabPicked: () =>
            {
                // A newly picked creature starts with what the base game has for it.
                creature.commandable = RedeemPrefabCatalog.IsCommandableCreature(creature.prefabName);

                // Not built yet while the General tab picks the first creature for a new entry.
                if (commandable != null)
                    commandable.isOn = creature.commandable;

                refreshEquipItems?.Invoke();
            }, amountToAll);
            refreshEquipItems = BuildAppearanceTab(layouts[1], rows[1], creature);
            commandable = BuildBehaviorTab(layouts[2], rows[2], creature);
            BuildSpawnTab(layouts[3], rows[3], creature);

            for (int i = 0; i < layouts.Length; i++)
                list.SetTabContentHeight(i, Mathf.Abs(layouts[i].CurrentY));
        }

        private static void BuildGeneralTab(Step2RowLayout layout, EntrySettingRows<CreatureData> rows, CreatureData creature, Action onLabelChanged,
            bool allowDropsDefault, Action onPrefabPicked, Action amountToAll)
        {
            string firstPrefab = RedeemPrefabCatalog.CreaturePrefabs.Count > 0 ? RedeemPrefabCatalog.CreaturePrefabs[0].Value : null;

            // The dropdown shows its first option when no prefab is saved, so save that option too - otherwise it would
            // display a creature that was never actually stored.
            if (string.IsNullOrEmpty(creature.prefabName) && firstPrefab != null)
            {
                creature.prefabName = firstPrefab;
                onPrefabPicked();
                onLabelChanged?.Invoke();
            }

            List<DropdownOption> prefabOptions = RedeemPrefabCatalog.EnsureIncludesCurrentValue(RedeemPrefabCatalog.CreaturePrefabs, creature.prefabName);
            layout.DropdownRow("Prefab name", "Which creature prefab gets spawned.",
                prefabOptions, creature.prefabName, v =>
                {
                    // Picking the same creature again keeps the settings.
                    if (v == creature.prefabName)
                        return;

                    creature.prefabName = v;
                    onPrefabPicked();
                    onLabelChanged?.Invoke();
                },
                defaultValue: firstPrefab);

            rows.TextRow("Announcement message", $"Shown on screen when triggered. {Emphasis.Of("{{user}}")} is replaced with the redeemer's name.",
                c => ref c.announceMessage, "Optional announcement");

            layout.PairRow(
                () => rows.IntRow("Amount", "How many of this creature to spawn.",
                    c => ref c.amount, defaultValue: 1, onChanged: onLabelChanged, applyToAll: amountToAll),
                () => rows.IntRow("Max spawned", "This creature is not spawned while this many of it, spawned by redeems, already exist within 100 m of the player. 0 = no limit.",
                    c => ref c.maxSpawned, defaultValue: 0, min: 0));

            layout.PairRow(
                () => rows.IntRow("Level", "Star level of the creature (1 = none, up to 10 = max).",
                    c => ref c.level, defaultValue: 1, min: 1, max: 10),
                () => rows.FloatRow("Max health", "Replaces the creature's maximum health. 0 = the creature's own. Health scaling from the profile settings is applied on top.",
                    c => ref c.maxHealth, defaultValue: 0f, min: 0f, max: 1000000f));

            layout.PairRow(
                () => rows.FloatRow("Health scale", "Overrides how strongly this creature's health scales with the player's progression. 0 = use the profile setting. Only applies when creature scaling is on in Settings.",
                    c => ref c.healthScale, defaultValue: 0f, min: 0f),
                () => rows.FloatRow("Damage scale", "Overrides how strongly this creature's damage scales with the player's progression. 0 = use the profile setting. Only applies when creature scaling is on in Settings.",
                    c => ref c.damageScale, defaultValue: 0f, min: 0f));

            layout.PairRow(
                () => rows.ToggleRow("Is boss", "Treats the creature as a boss (boss health bar and music).",
                    c => ref c.isBoss, defaultValue: false),
                () => rows.ToggleRow("Allow drops", "Whether the creature drops its loot when killed. Off by default to prevent loot farming.",
                    c => ref c.allowDrops, defaultValue: allowDropsDefault));

            layout.PairRow(
                () => rows.ToggleRow("Rename", $"Whether the creature gets the {Emphasis.Of("Name")} on the right (or the redeemer's name when that is empty). Off keeps the creature's own name.",
                    c => ref c.rename, defaultValue: true),
                () => rows.TextRow("Name", "The name shown for the creature. Leave empty to use the redeemer's name.",
                    c => ref c.name, "Redeemer's name", emptyAsNull: true));
        }

        // Returns the action that fits Equip items to the current prefab, for when the prefab changes.
        private static Action BuildAppearanceTab(Step2RowLayout layout, EntrySettingRows<CreatureData> rows, CreatureData creature)
        {
            BuildColorRow(layout, rows, creature);

            layout.PairRow(
                () => rows.FloatRow("Size", "Overall size multiplier of the creature.",
                    c => ref c.size, defaultValue: 1f),
                () => rows.ToggleRow("Force color", $"Makes the {Emphasis.Of("Color")} above win even when the redeemer is a registered viewer with their own personal color. Off by default, so a viewer's own color takes priority.",
                    c => ref c.forceColor, defaultValue: false));

            // The row keeps this list for its reset button too, so a prefab change refills it in place
            // instead of handing the row a new one.
            var equipOptions = new List<DropdownOption>();

            SearchableChecklist equipItems = rows.ChecklistRow("Equip items",
                "Items the creature wears or holds, e.g. a helmet or a tankard. They are added to the creature's inventory and equipped; the slot is chosen by the item type and replaces whatever was there. A held item can be swapped out for a weapon when the creature has a target. Only available for Skeletons and Draugr (Draugr: held items and helmets only), and only lists the items this creature can use; picking another creature removes the ones it can't.",
                equipOptions, c => ref c.equipItems,
                hasSetting: c => CreatureGearHelper.IsGearSupported(c.prefabName),
                canUse: (c, item) => RedeemPrefabCatalog.CanEquip(c.prefabName, item));

            Action refresh = () => RefreshEquipItems(equipItems, equipOptions, creature);
            refresh();

            rows.ChecklistRow("Remove equipment",
                $"Parts of the creature's default loadout to take away before the {Emphasis.Of("Equip items")} are equipped. Removed items leave its inventory, so it can't use them again. Warning: removing weapons also removes a creature's natural attacks and can leave it unable to attack. A weapon you add above sits alongside its default weapons unless you remove those too.",
                RemoveEquipmentOptions, c => ref c.removeEquipment);

            return refresh;
        }

        // Fits Equip items to the creature's current prefab: removes saved items it can't use, lists
        // only the items it can use, and disables the list when it isn't a supported creature.
        // Runs when the creature is opened and when its prefab changes, so a profile is cleaned up as
        // soon as the creature is opened (and saved with the redeem). CreatureGearHelper skips such
        // items at spawn too, for profiles not opened since.
        private static void RefreshEquipItems(SearchableChecklist checklist, List<DropdownOption> options, CreatureData creature)
        {
            string prefab = creature.prefabName;
            List<string> values = creature.equipItems ?? (creature.equipItems = new List<string>());

            values.RemoveAll(item => !RedeemPrefabCatalog.CanEquip(prefab, item));

            options.Clear();
            options.AddRange(RedeemPrefabCatalog.GetEquippableItemsFor(prefab));

            // A saved item that is no longer in the catalog still has to show up (and stay checked).
            List<DropdownOption> withSaved = options;
            foreach (string value in values)
                withSaved = RedeemPrefabCatalog.EnsureIncludesCurrentValue(withSaved, value);

            if (withSaved != options)
            {
                options.Clear();
                options.AddRange(withSaved);
            }

            checklist.SetOptions(options, values);
            checklist.Interactable = CreatureGearHelper.IsGearSupported(prefab);
        }

        // Returns the Commandable toggle, which changes along with the prefab.
        private static Toggle BuildBehaviorTab(Step2RowLayout layout, EntrySettingRows<CreatureData> rows, CreatureData creature)
        {
            Toggle commandable = null;

            layout.PairRow(
                () => rows.ToggleRow("Friendly", "Whether the creature is friendly toward the player.",
                    c => ref c.friendly, defaultValue: false),
                () => commandable = rows.ToggleRow("Commandable", $"Requires {Emphasis.Of("Friendly")} to be enabled. Whether the player can command this creature. Picking a creature sets this to what the game itself has for it.",
                    c => ref c.commandable, getDefault: () => RedeemPrefabCatalog.IsCommandableCreature(creature.prefabName)));

            layout.PairRow(
                () => rows.ToggleRow("Fully passive", "The creature never targets anything and nothing targets it, not even wild monsters. Players can still kill it manually.",
                    c => ref c.fullyPassive, defaultValue: false),
                () => rows.ToggleRow("Always follow owner", $"Requires {Emphasis.Of("Friendly")} to be enabled. The creature always follows the player, independent of {Emphasis.Of("Commandable")}, and keeps closing the distance instead of stopping a few meters away.",
                    c => ref c.alwaysFollowOwner, defaultValue: false));

            layout.PairRow(
                () => rows.ToggleRow("Mist vision", "Whether the creature can see through Mist when looking for targets. Off lets Mist hide the player from it.",
                    c => ref c.mistVision, defaultValue: true),
                () => rows.ToggleRow("Allow damage structures", "Whether the creature's attacks can damage buildings and other structures. Turn off to stop it wrecking a base.",
                    c => ref c.allowDamageStructures, defaultValue: true));

            layout.PairRow(
                () => rows.FloatRow("Idle sound interval", $"Seconds between the creature's idle sound effect (e.g. a Fuling's laugh); it then always plays instead of the default ~50% chance. 0 = the creature's default behavior. Ignored when {Emphasis.Of("Mute sounds")} is on.",
                    c => ref c.idleSoundInterval, defaultValue: 0f, min: 0f),
                () => rows.ToggleRow("Mute sounds", "Stops the creature from making its idle sound effect (e.g. a Fuling's laugh) and its alert sound (e.g. a roar when it notices you) at all.",
                    c => ref c.muteIdleSound, defaultValue: false));

            layout.PairRow(
                () => rows.ToggleRow("Talks", $"Whether the creature says something above its head. Needs a {Emphasis.Of("Talk message")} below.",
                    c => ref c.talks, defaultValue: false),
                () => rows.FloatRow("Talk interval", "Seconds between messages. An interval of 3 or more repeats the message(s) for as long as the creature lives; anything below 3 says it just once.",
                    c => ref c.talkInterval, defaultValue: 0f, min: 0f));

            rows.TextRow("Talk message", $"What the creature says. Separate several messages with a semicolon (;). {Emphasis.Of("{{user}}")} is replaced with the redeemer's name. Leave empty for none. Only used when {Emphasis.Of("Talks")} is on. On a redeem that asks the viewer for input, the viewer's message replaces this.",
                c => ref c.talkMessage, "Optional message", emptyAsNull: true);

            rows.FloatRow("Speed multiplier", "Multiplies the creature's walking and running speed (1 = normal speed).",
                c => ref c.speedMultiplier, defaultValue: 1f, min: 0f);

            return commandable;
        }

        private static void BuildSpawnTab(Step2RowLayout layout, EntrySettingRows<CreatureData> rows, CreatureData creature)
        {
            List<DropdownOption> conditionOptions = RedeemWizard.GetAvailableConditionOptions();
            layout.PairRow(
                () => rows.DropdownRow("Add condition", "The creature only spawns once this condition is met. None = always.",
                    RedeemPrefabCatalog.EnsureIncludesCurrentValue(conditionOptions, creature.unlockCondition), c => ref c.unlockCondition, defaultValue: ""),
                () => rows.DropdownRow("Remove condition", "The creature no longer spawns once this condition is met. None = never removed.",
                    RedeemPrefabCatalog.EnsureIncludesCurrentValue(conditionOptions, creature.lockCondition), c => ref c.lockCondition, defaultValue: ""));

            List<DropdownOption> positionOptions = RedeemPrefabCatalog.EnsureIncludesCurrentValue(PositionOptions, creature.position);
            layout.PairRow(
                () => rows.DropdownRow("Position", $"Where the creature spawns, relative to the player (or to the chest, for a chest's loot). World position treats the {Emphasis.Of("Position offset")} below as absolute world coordinates.",
                    positionOptions, c => ref c.position,
                    defaultValue: SpawnPositionType.Random, showSearch: false),
                () => rows.FloatRow("Position radius", "How far from the spawn point a creature can appear. Only used by the Random and Random flying positions.",
                    c => ref c.positionRadius, defaultValue: 10f, min: 0f));

            creature.positionOffset ??= new PositionOffsetData();
            rows.OffsetRow("Position offset (X / Y / Z)", "Shifts the spawn point by this many meters, left to right: X (sideways), Y (up) and Z (forward). Ignored by the Random positions, except Random behind.",
                c => ref c.positionOffset);

            rows.ToggleRow("Face player", "Whether the creature spawns facing the player instead of in a random direction.",
                c => ref c.facePlayer, defaultValue: false);
        }

        // Color + Emission color on one row. The emission is "linked" to the main color while
        // CreatureData.emissionColor is empty: its swatch then follows the main swatch, and picking
        // (or resetting to) the main color stores null so a later main-color change keeps the glow in
        // step. Same behavior as ViewerEditDialog.
        private static void BuildColorRow(Step2RowLayout layout, EntrySettingRows<CreatureData> rows, CreatureData creature)
        {
            GameObject emissionSwatch = null;

            // An emission that follows Color shows the main color.
            Action paintFollowingEmission = () =>
            {
                if (string.IsNullOrEmpty(creature.emissionColor))
                    SetSwatchColor(emissionSwatch, creature.color ?? DefaultColor);
            };

            layout.PairRow(
                () => rows.ColorRow("Color", "Overrides the creature's color. Leave default for no override.",
                    creature.color ?? DefaultColor, c => c.color, (c, v) => c.color = v, defaultValue: DefaultColor, onChanged: paintFollowingEmission),
                () => emissionSwatch = rows.ColorRow("Emission color", $"Overrides the color of the creature's glow. Follows {Emphasis.Of("Color")} until a different color is picked here.",
                    string.IsNullOrEmpty(creature.emissionColor) ? creature.color ?? DefaultColor : creature.emissionColor,
                    c => c.emissionColor, SetEmissionColor, defaultValue: "", onChanged: paintFollowingEmission));
        }

        // An emission equal to the creature's own color is stored as null, so it follows that color.
        // That goes for the All button too: an emission that follows Color makes every creature follow its own color.
        private static void SetEmissionColor(CreatureData creature, string hex)
        {
            bool follows = string.IsNullOrEmpty(hex) || string.Equals(hex, creature.color ?? DefaultColor, StringComparison.OrdinalIgnoreCase);
            creature.emissionColor = follows ? null : hex;
        }

        // CreateColorField's swatch has no "set color" API - paint the overlay Image the picker paints.
        private static void SetSwatchColor(GameObject swatch, string hex)
        {
            if (swatch != null && ColorUtility.TryParseHtmlString(hex, out Color color))
                swatch.transform.Find("ColorOverlay").GetComponent<Image>().color = color;
        }
    }
}
