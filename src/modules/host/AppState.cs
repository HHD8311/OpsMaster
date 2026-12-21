using System;
using System.IO;

namespace NetPilot
{
    // ================================================================
    //  全局应用状态：文档 / 设置 / 事件（页面之间共享）
    // ================================================================
    internal sealed class AppState
    {
        public readonly HostsStore Store;
        public AppSettings Settings;
        public HostsDocument Doc;
        public string SavedText = "";
        public bool HostsReadOnly;
        public DateTime HostsModified = DateTime.MinValue;
        public bool Dirty;

        public event Action DocumentChanged;
        public event Action HostsSaved;
        public event Action SettingsChanged;

        public AppState(HostsStore store)
        {
            Store = store;
            Settings = AppSettings.Load(store.SettingsFile);
            LoadFromDisk();
        }

        public bool IsAdmin { get { return Store.IsAdmin; } }
        public string NewLine { get { return Settings.NewLine; } }

        public string SerializeCurrent()
        {
            return Doc.Serialize(Settings.NormalizeOnSave, Settings.NewLine);
        }

        public void LoadFromDisk()
        {
            bool ro;
            DateTime mod;
            SavedText = Store.ReadHostsText(out ro, out mod);
            HostsReadOnly = ro;
            HostsModified = mod;
            Doc = HostsDocument.Parse(SavedText);
            Dirty = false;
        }

        public void RefreshMeta()
        {
            try
            {
                if (File.Exists(Store.HostsPath))
                {
                    FileAttributes attrs = File.GetAttributes(Store.HostsPath);
                    HostsReadOnly = (attrs & FileAttributes.ReadOnly) == FileAttributes.ReadOnly;
                    HostsModified = File.GetLastWriteTime(Store.HostsPath);
                }
            }
            catch { }
        }

        public void MarkDirty()
        {
            Dirty = true;
            RaiseDoc();
        }

        public void RaiseDoc() { if (DocumentChanged != null) DocumentChanged(); }
        public void RaiseSaved() { if (HostsSaved != null) HostsSaved(); }
        public void RaiseSettings() { if (SettingsChanged != null) SettingsChanged(); }

        public void SaveSettings()
        {
            try { Settings.Save(Store.SettingsFile); } catch { }
        }

        // 保存当前文档到系统 hosts
        public bool SaveCurrent(out string error)
        {
            error = null;
            if (!Store.IsAdmin)
            {
                error = "当前不是以管理员身份运行，无法写入系统 hosts 文件。请点击右上角「以管理员身份重启」。";
                return false;
            }
            try
            {
                if (Settings.AutoBackup) Store.CreateBackup("保存前自动备份");
                string text = SerializeCurrent();
                Store.WriteHosts(text, Settings.EncodingName);
                SavedText = text;
                Dirty = false;
                RefreshMeta();
                string flushed = "";
                if (Settings.FlushDnsAfterSave)
                {
                    string d;
                    if (Diagnostics.FlushDns(out d)) flushed = "，DNS 缓存已刷新";
                    else flushed = "（刷新 DNS 失败：" + d + "）";
                }
                Store.Log("保存", "写入 hosts：" + Doc.Entries.Count + " 条记录" + (Settings.AutoBackup ? "，已自动备份" : "") + flushed);
                RaiseSaved();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Store.Log("保存失败", ex.Message);
                return false;
            }
        }

        // 直接用一段文本覆盖 hosts（还原备份 / 应用方案 / 恢复默认）
        public bool WriteText(string text, string note, out string error)
        {
            error = null;
            if (!Store.IsAdmin)
            {
                error = "当前不是以管理员身份运行，无法写入系统 hosts 文件。请点击右上角「以管理员身份重启」。";
                return false;
            }
            try
            {
                if (Settings.AutoBackup) Store.CreateBackup(note + "·自动备份");
                // 统一换行
                string normalized = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", Settings.NewLine);
                Store.WriteHosts(normalized, Settings.EncodingName);
                string flushed = "";
                if (Settings.FlushDnsAfterSave)
                {
                    string d;
                    if (Diagnostics.FlushDns(out d)) flushed = "，DNS 缓存已刷新";
                }
                LoadFromDisk();
                Store.Log("写入", note + flushed);
                RaiseSaved();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Store.Log("写入失败", note + "：" + ex.Message);
                return false;
            }
        }
    }
}
