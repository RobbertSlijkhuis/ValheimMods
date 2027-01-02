using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WizshBoneTwitchIntegration.Models;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// The setting rows of one entry in an <see cref="EntryListEditor{TEntry}"/> (see its <c>Rows</c>):
    /// <see cref="Step2RowLayout"/>'s rows with an "All" button. A row gets the setting's field instead
    /// of a value and a callback (<c>c => ref c.allowDrops</c>), so editing the open entry and applying
    /// the setting to all entries always use the same field and the same title.
    /// </summary>
    internal class EntrySettingRows<TData> where TData : CloneableData
    {
        /// <summary>Points at a setting's field in the given data.</summary>
        public delegate ref T Field<T>(TData data);

        /// <summary>
        /// Makes an All button's action: runs <paramref name="copy"/> for every other entry's data that
        /// passes <paramref name="hasSetting"/> (null = all of them).
        /// </summary>
        public delegate Action ApplyToAllFactory(string label, Action<TData> copy, Func<TData, bool> hasSetting);

        private readonly Step2RowLayout m_layout;
        private readonly TData m_data;
        private readonly ApplyToAllFactory m_applyToAll;

        public EntrySettingRows(Step2RowLayout layout, TData data, ApplyToAllFactory applyToAll)
        {
            m_layout = layout;
            m_data = data;
            m_applyToAll = applyToAll;
        }

        // For a value that can be shared between entries as it is (not a list or nested data).
        private Action CopyToAll<T>(string label, Field<T> field)
        {
            return m_applyToAll(label, other => field(other) = field(m_data), null);
        }

        /// <param name="emptyAsNull">Stores an emptied box as null instead of "".</param>
        public InputField TextRow(string label, string description, Field<string> field, string placeholder, bool emptyAsNull = false)
        {
            return m_layout.TextRow(label, description, field(m_data) ?? "", placeholder,
                v => field(m_data) = emptyAsNull && string.IsNullOrEmpty(v) ? null : v,
                defaultValue: "", applyToAll: CopyToAll(label, field));
        }

        /// <param name="onChanged">Optional. Runs after an edit, e.g. to refresh the list's labels.</param>
        /// <param name="applyToAll">Optional. Replaces the All button's action, for a setting that also exists outside <typeparamref name="TData"/>.</param>
        public InputField IntRow(string label, string description, Field<int> field, int defaultValue = 0,
            int min = GuiFieldBuilder.DefaultMin, int max = GuiFieldBuilder.DefaultMax, Action onChanged = null, Action applyToAll = null)
        {
            return m_layout.IntRow(label, description, field(m_data), v =>
            {
                field(m_data) = v;
                onChanged?.Invoke();
            },
            defaultValue: defaultValue, min: min, max: max, applyToAll: applyToAll ?? CopyToAll(label, field));
        }

        /// <param name="onChanged">Optional. Runs after an edit, e.g. to refresh the list's labels.</param>
        public InputField FloatRow(string label, string description, Field<float> field, float defaultValue = 0f,
            float min = GuiFieldBuilder.DefaultMin, float max = GuiFieldBuilder.DefaultMax, Action onChanged = null)
        {
            return m_layout.FloatRow(label, description, field(m_data), v =>
            {
                field(m_data) = v;
                onChanged?.Invoke();
            },
            defaultValue: defaultValue, min: min, max: max, applyToAll: CopyToAll(label, field));
        }

        public Toggle ToggleRow(string label, string description, Field<bool> field, bool defaultValue = false)
        {
            return ToggleRow(label, description, field, () => defaultValue);
        }

        /// <summary>For a default that depends on another field: it is looked up when the reset button is clicked.</summary>
        public Toggle ToggleRow(string label, string description, Field<bool> field, Func<bool> getDefault)
        {
            return m_layout.ToggleRow(label, description, field(m_data), v => field(m_data) = v, getDefault, CopyToAll(label, field));
        }

        public SearchableDropdown DropdownRow(string label, string description, List<DropdownOption> options, Field<string> field,
            string defaultValue = null, bool showSearch = true)
        {
            return m_layout.DropdownRow(label, description, options, field(m_data) ?? "", v => field(m_data) = v,
                defaultValue: defaultValue, showSearch: showSearch, applyToAll: CopyToAll(label, field));
        }

        /// <param name="hasSetting">Optional. Which entries the All button may change.</param>
        /// <param name="canUse">Optional. Whether an entry can use a checked value: the All button leaves out the ones it can't.</param>
        public SearchableChecklist ChecklistRow(string label, string description, List<DropdownOption> options, Field<List<string>> field,
            Func<TData, bool> hasSetting = null, Func<TData, string, bool> canUse = null)
        {
            return m_layout.ChecklistRow(label, description, options, field(m_data) ?? new List<string>(), v => field(m_data) = v,
                applyToAll: m_applyToAll(label, other =>
                {
                    // Always a new list: the entries must not share one.
                    var values = new List<string>(field(m_data) ?? new List<string>());
                    if (canUse != null)
                        values.RemoveAll(value => !canUse(other, value));
                    field(other) = values;
                }, hasSetting));
        }

        public InputField[] OffsetRow(string label, string description, Field<PositionOffsetData> field)
        {
            // A new object on every change and for every entry: the entries must not share one.
            return m_layout.Vector3Row(label, description, field(m_data)?.ToVector() ?? Vector3.zero,
                v => field(m_data) = new PositionOffsetData { x = v.x, y = v.y, z = v.z },
                applyToAll: m_applyToAll(label, other =>
                {
                    Vector3 offset = field(m_data)?.ToVector() ?? Vector3.zero;
                    field(other) = new PositionOffsetData { x = offset.x, y = offset.y, z = offset.z };
                }, null));
        }

        /// <param name="shownValue">The color the swatch starts with, which can differ from the stored one (null = a default).</param>
        /// <param name="get">The stored color.</param>
        /// <param name="set">Stores a color, for an edit and for the All button.</param>
        /// <param name="onChanged">Optional. Runs after an edit.</param>
        public GameObject ColorRow(string label, string description, string shownValue, Func<TData, string> get, Action<TData, string> set,
            string defaultValue, Action onChanged = null)
        {
            return m_layout.ColorRow(label, description, shownValue, v =>
            {
                set(m_data, v);
                onChanged?.Invoke();
            },
            defaultValue: defaultValue, applyToAll: m_applyToAll(label, other => set(other, get(m_data)), null));
        }
    }
}
