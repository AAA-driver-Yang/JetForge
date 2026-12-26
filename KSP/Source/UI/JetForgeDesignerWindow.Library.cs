using System.Collections.Generic;
using System.IO;
using JetForge.Core;
using UnityEngine;

namespace JetForge.UI
{
    public partial class JetForgeDesignerWindow
    {
        private List<UserDesignEntry> _userEntries, _history, _shared;
        private string _userMessage = "";
        private string _selectedPath, _renamingPath, _deletePath;
        private string _renameText = "";
        private CompareResult _compare;
        private string _compareName = "";
        private string _historyName = "";

        private void DrawLibrary()
        {
            Section(Loc.T("发动机预设", "Engine presets"));
            Note(Loc.T("选择预设将替换当前草稿。", "Selecting a preset replaces the current draft."));
            GUILayout.BeginHorizontal();
            IList<PresetInfo> presets = Presets.All;
            for (int i = 0; i < presets.Count; i++)
            {
                if (i > 0 && i % 5 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
                if (GUILayout.Button(presets[i].Key, _button)) LoadPreset(presets[i]);
            }
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(_presetNote)) Note(_presetNote);

            Section(Loc.T("我的设计", "My designs"));
            if (_userEntries == null) RefreshUserList();
            _edit.DesignName = TextField(Loc.T("名称", "Name"), _edit.DesignName);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("保存草稿", "Save draft"), _button)) SaveCurrentAsUserDesign();
            if (GUILayout.Button(Loc.T("导入设计…", "Import designs…"), _button))
            {
                _shared = UserLibrary.Shared(UserDesignDir);
                _userMessage = "";
            }
            if (GUILayout.Button(Loc.T("刷新", "Refresh"), _button))
            {
                RefreshUserList();
                if (_shared != null) _shared = UserLibrary.Shared(UserDesignDir);
            }
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(_userMessage)) Note(_userMessage);
            if (_shared != null) DrawShared();
            if (_userEntries.Count == 0) Note(Loc.T("暂无已保存的设计。", "No saved designs yet."));
            else Note(Loc.T("点击设计名称可查看对比、历史和文件操作。", "Select a name to compare designs, view history or manage files."));
            foreach (UserDesignEntry e in _userEntries)
            {
                bool selected = _selectedPath == e.Path;
                GUILayout.BeginHorizontal();
                if (OptionButton(selected, e.Name, GUILayout.MinHeight(28f)))
                {
                    _selectedPath = selected ? null : e.Path;
                    _renamingPath = _deletePath = null;
                    _compare = null;
                    _history = null;
                    _userMessage = "";
                }
                GUILayout.Label(e.Modified.ToString("yyyy-MM-dd HH:mm"), _note, GUILayout.Width(142f), GUILayout.Height(28f));
                if (GUILayout.Button(Loc.T("载入", "Load"), _button, GUILayout.Width(78f))) LoadUserDesign(e);
                GUILayout.EndHorizontal();
                if (selected && DrawEntryActions(e)) { RefreshUserList(); break; }
            }
        }

        // Only the selected row expands. Refresh the list after a file operation, outside the row.
        private bool DrawEntryActions(UserDesignEntry e)
        {
            bool changed = false;
            GUILayout.BeginHorizontal();
            if (_renamingPath == e.Path)
            {
                _renameText = GUILayout.TextField(_renameText, GUILayout.ExpandWidth(true));
                if (GUILayout.Button(Loc.T("确认改名", "Rename"), _button, GUILayout.Width(100f)))
                {
                    string err;
                    string path = UserLibrary.Rename(UserDesignDir, e.Path, _renameText, out err);
                    _userMessage = path == null ? err : Loc.T("已改名为 ", "Renamed to ") + Path.GetFileNameWithoutExtension(path);
                    _selectedPath = path;
                    _renamingPath = null;
                    changed = true;
                }
                if (GUILayout.Button(Loc.T("取消", "Cancel"), _button, GUILayout.Width(82f))) _renamingPath = null;
            }
            else if (_deletePath == e.Path)
            {
                GUILayout.Label(string.Format(Loc.T("删除「{0}」？", "Delete “{0}”?"), e.Name), _body);
                if (GUILayout.Button(Loc.T("确认删除", "Delete"), _button, GUILayout.Width(100f)))
                {
                    _userMessage = (UserLibrary.Delete(e.Path) ? Loc.T("已删除 ", "Deleted ") : Loc.T("无法删除 ", "Could not delete ")) + e.Name;
                    _deletePath = _selectedPath = null;
                    changed = true;
                }
                if (GUILayout.Button(Loc.T("取消", "Cancel"), _button, GUILayout.Width(82f))) _deletePath = null;
            }
            else
            {
                if (GUILayout.Button(Loc.T("对比", "Compare"), _button))
                {
                    string err;
                    EngineDesignData other = UserLibrary.Load(e.Path, out err);
                    _compare = other != null ? DesignCompare.Run(_edit, other) : null;
                    _compareName = e.Name;
                    _history = null;
                    _userMessage = other == null ? err : "";
                }
                if (GUILayout.Button(Loc.T("历史", "History"), _button))
                {
                    _history = UserLibrary.History(UserDesignDir, e.Name);
                    _historyName = e.Name;
                    _compare = null;
                    _userMessage = _history.Count == 0 ? Loc.T("暂无历史版本。", "No previous versions.") : "";
                }
                if (GUILayout.Button(Loc.T("改名", "Rename"), _button)) { _renamingPath = e.Path; _renameText = e.Name; }
                if (GUILayout.Button(Loc.T("复制", "Copy"), _button))
                {
                    string err;
                    string path = UserLibrary.Copy(UserDesignDir, e.Path, UserLibrary.CopyName(UserDesignDir, e.Name), out err);
                    _userMessage = path == null ? err : Loc.T("已复制为 ", "Copied to ") + Path.GetFileNameWithoutExtension(path);
                    changed = true;
                }
                if (GUILayout.Button(Loc.T("导出", "Export"), _button))
                {
                    string err;
                    string path = UserLibrary.Export(UserDesignDir, e.Path, out err);
                    _userMessage = path == null ? err : Loc.T("已导出到 ", "Exported to ") + UserLibrary.SharedDirName + "/" + Path.GetFileName(path);
                    if (_shared != null) _shared = UserLibrary.Shared(UserDesignDir);
                }
                if (GUILayout.Button(Loc.T("删除…", "Delete…"), _button)) _deletePath = e.Path;
            }
            GUILayout.EndHorizontal();
            if (!changed && _compare != null) DrawCompare();
            if (!changed && _history != null && _history.Count > 0) DrawHistory();
            return changed;
        }

        /// <summary>把一套真机参数装进草稿。只改草稿，不碰零件——玩家点「应用」才生效。</summary>
        private void LoadPreset(PresetInfo p)
        {
            ReadPowerDraft();
            _edit = Presets.Build(p.Key);
            _stageEditor = null;
            _presetNote = p.Label + "  " + p.Note;
            _userMessage = "";
            Recompute();
            _undo.Reset(_edit);
        }

        /// <summary>玩家自存设计放哪儿。用 KSPUtil 而不是相对路径——游戏的工作目录不一定是 KSP 根目录。</summary>
        internal static string UserDesignDir
        {
            get { return KSPUtil.ApplicationRootPath + "GameData/JetForge/UserDesigns"; }
        }

        private void RefreshUserList()
        {
            _userEntries = UserLibrary.List(UserDesignDir);
        }

        private void SaveCurrentAsUserDesign()
        {
            if (!_powerEdited) ReadPowerDraft();
            var snapshot = _edit.Clone();
            snapshot.PowerSettings = new LibraryPower(_drive, _mw, _kw, _share);
            string path = UserLibrary.Save(UserDesignDir, snapshot.DesignName, snapshot);
            if (path == null)
            {
                _userMessage = Loc.T("无法保存，请检查目录权限和剩余空间。", "Could not save. Check folder permissions and free space.");
            }
            else
            {
                _userMessage = Loc.T("已保存到 UserDesigns", "Saved to UserDesigns") + Path.DirectorySeparatorChar
                    + Path.GetFileName(path);
                // 存成功但旧版本没留下来时要说一声：玩家以为有后悔药，点「史」却是空的。
                if (!string.IsNullOrEmpty(UserLibrary.LastSnapshotError))
                {
                    _userMessage += Loc.T("（未能备份上一版本）", " (previous version was not backed up) ")
                        + UserLibrary.LastSnapshotError;
                }
            }
            RefreshUserList();
        }

        private void LoadLibraryDraft(EngineDesignData design)
        {
            _edit = design;
            var power = design.PowerSettings;
            if (power == null)
            {
                ReadPowerDraft();
                return;
            }
            _drive = power.Source;
            _mw = power.MW;
            _kw = power.KW;
            _share = power.GeneratorPercent;
            _powerEdited = true;
        }

        private void LoadUserDesign(UserDesignEntry e)
        {
            string err;
            EngineDesignData loaded = UserLibrary.Load(e.Path, out err);
            if (loaded == null)
            {
                _userMessage = Loc.T("无法读取「", "Cannot read '") + e.Name + Loc.T("」：", "': ") + err;
                return;
            }
            LoadLibraryDraft(loaded);
            _stageEditor = null;
            _undo.Reset(_edit);
            _presetNote = "";
            _userMessage = string.Format(Loc.T("已将「{0}」载入草稿", "Loaded “{0}” into the draft"), e.Name);
            // 老存档读得回来是硬要求，但"有些数是缺省填的"得说出来，否则玩家以为那是他当年调的。
            if (!string.IsNullOrEmpty(loaded.MigrationNote)) _userMessage = loaded.MigrationNote;
            Recompute();
        }

        /// <summary>
        /// 两台设计并排比读数。左边是现在手上这台，右边是库里选中的那台。
        /// 每行只说"这个读数谁更好"，不给总分——推力大 10% 与造价低 10% 不是同一种好，
        /// 拍个总分等于替玩家定权重。
        /// </summary>
        private void DrawCompare()
        {
            GUILayout.Space(4f);
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label(string.Format(Loc.T("对比    当前草稿  /  {0}", "Compare    Draft  /  {0}"), _compareName), _body, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(Loc.T("关闭", "Close"), _button, GUILayout.Width(76f)))
            {
                _compare = null;
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                return;
            }
            GUILayout.EndHorizontal();

            if (!_compare.BothOk)
            {
                if (!string.IsNullOrEmpty(_compare.ErrorA)) Note(Loc.T("草稿求解失败　", "Draft failed to solve  ") + _compare.ErrorA);
                if (!string.IsNullOrEmpty(_compare.ErrorB)) Note(Loc.T("存档求解失败　", "Saved design failed to solve  ") + _compare.ErrorB);
            }
            else
            {
                for (int i = 0; i < _compare.Rows.Count; i++)
                {
                    CompareRow row = _compare.Rows[i];
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(row.Label, _body, GUILayout.ExpandWidth(true));
                    int w = row.Winner();
                    GUILayout.Label(Num(row, row.A), w > 0 ? _heading : _body, GUILayout.Width(136f));
                    GUILayout.Label(Num(row, row.B), w < 0 ? _heading : _body, GUILayout.Width(136f));
                    GUILayout.EndHorizontal();
                }
                Note(string.Format(Loc.T("草稿占优 {0} 项，存档占优 {1} 项。", "Draft leads on {0} metrics, saved design on {1}."),
                    _compare.BetterA, _compare.BetterB));
            }
            GUILayout.EndVertical();
        }

        private static string Num(CompareRow row, double v)
        {
            string s = v.ToString(row.Format, System.Globalization.CultureInfo.InvariantCulture);
            return string.IsNullOrEmpty(row.Unit) ? s : s + " " + row.Unit;
        }

        /// <summary>
        /// 交换站面板：Shared 目录里的文件，一行一个，点「入」收进库。
        /// 顺手把目录路径显示出来——玩家得知道该把别人给的文件往哪放。
        /// </summary>
        private void DrawShared()
        {
            GUILayout.Space(4f);
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label(string.Format(Loc.T("共享目录 {0}（{1} 个文件）", "Shared folder {0} ({1} files)"),
                UserLibrary.SharedDirName, _shared.Count), _body, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(Loc.T("关闭", "Close"), _button, GUILayout.Width(76f)))
            {
                _shared = null;
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                return;
            }
            GUILayout.EndHorizontal();

            Note(Loc.T("将要导入的文件放入此目录　", "Place files to import in this folder  ")
                + UserLibrary.SharedDir(UserDesignDir));

            for (int i = 0; i < _shared.Count; i++)
            {
                UserDesignEntry s = _shared[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(s.Name + "　" + s.Modified.ToString("MM-dd HH:mm"), _body, GUILayout.ExpandWidth(true));
                if (GUILayout.Button(Loc.T("导入", "Import"), _button, GUILayout.Width(84f)))
                {
                    string ierr;
                    string ip = UserLibrary.Import(UserDesignDir, s.Path, out ierr);
                    if (ip == null)
                    {
                        _userMessage = Loc.T("导入失败　", "Import failed  ") + (ierr ?? "");
                    }
                    else
                    {
                        _userMessage = Loc.T("已导入　", "Imported ") + Path.GetFileNameWithoutExtension(ip);
                        RefreshUserList();
                    }
                    GUILayout.EndHorizontal();
                    break;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
        }

        /// <summary>
        /// 旧版本列表。每一行是"某次保存之前的那个文件"，点「回到这份」就把它换回来。
        /// 恢复本身也会先留一份底——玩家点错一下不该把当前状态弄丢。
        /// </summary>
        private void DrawHistory()
        {
            GUILayout.Space(4f);
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label(string.Format(Loc.T("「{0}」版本历史（最多 {1} 份）", "Version history for {0} (up to {1} versions)"),
                _historyName, UserLibrary.HistoryKeep), _body, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(Loc.T("关闭", "Close"), _button, GUILayout.Width(76f)))
            {
                _history = null;
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                return;
            }
            GUILayout.EndHorizontal();

            for (int i = 0; i < _history.Count; i++)
            {
                UserDesignEntry h = _history[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(h.Name + "　" + h.Modified.ToString("MM-dd HH:mm"), _body, GUILayout.ExpandWidth(true));
                if (GUILayout.Button(Loc.T("恢复", "Restore"), _button, GUILayout.Width(84f)))
                {
                    string herr;
                    string hp = UserLibrary.Restore(UserDesignDir, _historyName, h.Path, out herr);
                    if (hp == null)
                    {
                        _userMessage = Loc.T("恢复失败　", "Restore failed  ") + (herr ?? "");
                    }
                    else
                    {
                        EngineDesignData got = UserLibrary.Load(hp, out herr);
                        if (got == null)
                        {
                            _userMessage = Loc.T("无法读取恢复的文件　", "Could not read the restored file  ") + (herr ?? "");
                        }
                        else
                        {
                            LoadLibraryDraft(got);
                            _undo.Reset(_edit);
                            _presetNote = "";
                            _userMessage = Loc.T("已恢复 ", "Restored ") + h.Name
                                + Loc.T("（已备份当前版本）", " (current version backed up)");
                            Recompute();
                        }
                    }
                    _history = UserLibrary.History(UserDesignDir, _historyName);
                    RefreshUserList();
                    GUILayout.EndHorizontal();
                    break;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
        }

    }
}
