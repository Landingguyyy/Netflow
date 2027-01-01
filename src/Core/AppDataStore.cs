using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace NetTraffic.Core
{
    /// <summary>
    /// JSON persistence with atomic replace and a previous-version backup.
    /// </summary>
    public static class AppDataStore
    {
        public static string DefaultDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "NetTrafficMeter");
            }
        }

        public static string BackupPath(string path)
        {
            return path + ".bak";
        }

        public static AppData Load(string path, out string warning)
        {
            warning = null;
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path");
            string backup = BackupPath(path);
            if (!File.Exists(path))
            {
                if (File.Exists(backup))
                {
                    AppData fromBackup;
                    Exception ignored;
                    if (TryRead(backup, out fromBackup, out ignored))
                    {
                        warning = "主数据文件不存在，已从备份恢复。";
                        return fromBackup;
                    }
                }
                return new AppData();
            }

            AppData main;
            Exception mainError;
            if (TryRead(path, out main, out mainError))
            {
                return main;
            }

            string quarantined = Quarantine(path);
            if (File.Exists(backup))
            {
                AppData fromBackup;
                Exception ignored;
                if (TryRead(backup, out fromBackup, out ignored))
                {
                    warning = "主数据文件损坏，已从备份恢复。" + (quarantined == null ? "" : "损坏文件已另存。");
                    return fromBackup;
                }
            }

            warning = "主数据文件损坏，已重新开始记录。"
                + (quarantined == null ? "" : "损坏文件已另存为：" + quarantined)
                + (mainError == null ? "" : " (" + mainError.Message + ")");
            return new AppData();
        }

        public static void Save(string path, AppData data)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path");
            if (data == null) throw new ArgumentNullException("data");
            data.Normalize();

            string directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            byte[] bytes;
            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppData));
            using (MemoryStream stream = new MemoryStream())
            {
                serializer.WriteObject(stream, data);
                bytes = stream.ToArray();
            }

            string temp = path + ".tmp";
            using (FileStream fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }

            if (File.Exists(path))
            {
                try
                {
                    File.Replace(temp, path, BackupPath(path), true);
                }
                catch (IOException)
                {
                    File.Copy(temp, path, true);
                    File.Delete(temp);
                }
            }
            else
            {
                File.Move(temp, path);
            }
        }

        /// <summary>
        /// Reads a JSON backup selected by the user. The file is only parsed and
        /// normalized here; it is not applied to the live data until the caller
        /// replaces its tracker contents.
        /// </summary>
        public static bool TryImport(string path, out AppData data, out string error)
        {
            data = null;
            error = null;
            if (string.IsNullOrEmpty(path))
            {
                error = "未指定备份文件路径。";
                return false;
            }
            if (!File.Exists(path))
            {
                error = "找不到备份文件。";
                return false;
            }
            AppData loaded;
            Exception ex;
            if (!TryRead(path, out loaded, out ex))
            {
                error = "备份文件无法读取：" + (ex == null ? "格式不正确。" : ex.Message);
                return false;
            }
            if (loaded.Networks == null || loaded.Networks.Count == 0)
            {
                error = "备份文件中没有可恢复的网络记录。";
                return false;
            }
            data = loaded;
            return true;
        }

        private static bool TryRead(string path, out AppData data, out Exception error)
        {
            data = null;
            error = null;
            try
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppData));
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    object obj = serializer.ReadObject(fs);
                    AppData loaded = obj as AppData;
                    if (loaded == null) throw new InvalidDataException("数据文件内容不是有效的应用数据。");
                    loaded.Normalize();
                    data = loaded;
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex;
                data = null;
                return false;
            }
        }

        private static string Quarantine(string path)
        {
            try
            {
                string target = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                int suffix = 1;
                while (File.Exists(target))
                {
                    target = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + suffix;
                    suffix++;
                }
                File.Move(path, target);
                return target;
            }
            catch
            {
                return null;
            }
        }
    }
}
