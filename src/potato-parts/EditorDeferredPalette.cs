using System;
using System.Collections;
using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;

namespace KoePartResidency
{
    // The additional catalog carries only small recipe descriptors. Native EditorLogic
    // receives an ordinary AvailablePart after the player selects a row.
    internal sealed class EditorDeferredPalette : MonoBehaviour
    {
        sealed class Row
        {
            internal string Id;
            internal string Title;
            internal string Group;
            internal string Thumbnail;
            internal string Caption;
        }

        internal StockPartCompiler Compiler;
        internal Action<string> WarmCategory;
        readonly Dictionary<string, string> groups = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly List<Row> rows = new List<Row>();
        readonly List<Row> filtered = new List<Row>();
        readonly Dictionary<string, Texture2D> visibleIcons = new Dictionary<string, Texture2D>(StringComparer.Ordinal);

        internal void ClearThumbnailCache() => visibleIcons.Clear();
        Rect window;
        Vector2 scroll;
        string query = "";
        string loading;
        string message;
        bool open;
        int iconStart = -1;
        int iconEnd;

        internal void SetGroups(IEnumerable<string> entries)
        {
            foreach (string entry in entries)
            {
                int separator = entry.IndexOf('|');
                if (separator > 0)
                    groups[entry.Substring(0, separator)] = entry.Substring(separator + 1);
            }
        }

        void OnGUI()
        {
            if (!HighLogic.LoadedSceneIsEditor || EditorLogic.fetch == null || Compiler == null ||
                HighLogic.CurrentGame?.Mode != Game.Modes.SANDBOX || !Compiler.HasPending)
            {
                Close();
                return;
            }
            if (!open && GUI.Button(new Rect(Screen.width - 182, 52, 170, 25), "On-demand parts"))
            {
                window = new Rect(Screen.width - 476, 82, 460, 440);
                Reload();
                open = true;
            }
            if (open)
                window = GUILayout.Window(GetInstanceID(), window, DrawWindow, "On-demand parts");
        }

        void Reload()
        {
            rows.Clear();
            foreach (var entry in Compiler.CatalogEntries())
            {
                string path = entry.Value.parent.url;
                int split = path.IndexOf('/');
                string mod = split > 0 ? path.Substring(0, split) : path;
                string category = entry.Value.config.GetValue("category") ?? "Other";
                if (category == "none" || category == "-1")
                    continue;
                string thumbnail = mod + "/Parts/@thumbs/" + entry.Key + "_icon";
                string title = entry.Value.config.GetValue("title") ?? entry.Key;
                if (title.StartsWith("#", StringComparison.Ordinal)) title = Localizer.Format(title);
                string categoryGroup = groups.TryGetValue(entry.Key, out string group) ? group : mod + " / " + category;
                rows.Add(new Row
                {
                    Id = entry.Key,
                    Title = title,
                    Group = categoryGroup,
                    Thumbnail = thumbnail,
                    Caption = title + "\n" + categoryGroup
                });
            }
            rows.Sort((a, b) =>
            {
                int group = StringComparer.Ordinal.Compare(a.Group, b.Group);
                return group != 0 ? group : StringComparer.OrdinalIgnoreCase.Compare(a.Title, b.Title);
            });
            Filter();
        }

        void Filter()
        {
            filtered.Clear();
            foreach (var row in rows)
                if (query.Length == 0 || row.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    row.Group.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    row.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    filtered.Add(row);
            scroll.y = 0;
            iconStart = -1;
            visibleIcons.Clear();
        }

        void Close()
        {
            if (!open)
                return;
            open = false;
            rows.Clear();
            filtered.Clear();
            visibleIcons.Clear();
            iconStart = -1;
        }

        void DrawWindow(int id)
        {
            GUILayout.BeginHorizontal();
            string updated = GUILayout.TextField(query, GUILayout.ExpandWidth(true));
            if (updated != query)
            {
                query = updated;
                Filter();
            }
            if (GUILayout.Button("Close", GUILayout.Width(65)))
                Close();
            GUILayout.EndHorizontal();
            if (loading != null || message != null)
                GUILayout.Label(loading != null ? "Loading " + loading : message);
            const float rowHeight = 43;
            Rect view = GUILayoutUtility.GetRect(420, 338);
            scroll = GUI.BeginScrollView(view, scroll,
                new Rect(0, 0, view.width - 19, Math.Max(view.height, filtered.Count * rowHeight)));
            int start = Math.Max(0, (int)(scroll.y / rowHeight));
            int end = Math.Min(filtered.Count, start + 1 + (int)Math.Ceiling(view.height / rowHeight));
            if (iconStart != start || iconEnd != end)
            {
                visibleIcons.Clear();
                iconStart = start;
                iconEnd = end;
            }
            for (int index = start; index < end; index++)
            {
                var row = filtered[index];
                float y = index * rowHeight;
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && loading == null && Compiler.IsPending(row.Id);
                if (GUI.Button(new Rect(37, y, view.width - 57, rowHeight - 3), row.Caption))
                {
                    loading = row.Id;
                    message = null;
                    WarmCategory?.Invoke(row.Group);
                    StartCoroutine(Place(EditorLogic.fetch, row.Id));
                }
                GUI.enabled = enabled;
                if (Event.current.type == EventType.Repaint)
                {
                    if (!visibleIcons.TryGetValue(row.Id, out var icon))
                    {
                        var database = GameDatabase.Instance;
                        icon = database.GetTexture(row.Thumbnail, false) ??
                               database.GetTexture(row.Thumbnail + "0", false);
                        visibleIcons.Add(row.Id, icon);
                    }
                    if (icon != null)
                        GUI.DrawTexture(new Rect(1, y + 3, 34, 34), icon, ScaleMode.ScaleToFit);
                }
            }
            GUI.EndScrollView();
            GUI.DragWindow(new Rect(0, 0, window.width, 20));
        }

        IEnumerator Place(EditorLogic editor, string id)
        {
            try
            {
                yield return Compiler.EnsureCompiled(id);
                if (editor != null && editor == EditorLogic.fetch)
                {
                    var available = PartLoader.getPartInfoByName(id);
                    if (available?.partPrefab != null)
                        editor.OnPartListIconTap(available);
                    else
                        message = "Could not place " + id;
                }
                Reload();
            }
            finally
            {
                loading = null;
            }
        }
    }
}
