using System;
using System.Collections.Generic;
using System.IO;
using SurfacePenPeek;

namespace TrackpadForceClick
{
    internal sealed class RecentDeepPressHistory
    {
        private const int Capacity = 8;
        private readonly Queue<string> entries = new Queue<string>();
        private bool enabled, recordingPress;
        private int downTick, deepTick;
        private DateTime recognizedAt;

        private readonly string logPath;
        private readonly Action<string> report;
        private bool dirty;

        internal RecentDeepPressHistory(bool enabled, string logPath = null, Action<string> report = null)
        {
            this.enabled = enabled;
            this.logPath = logPath;
            this.report = report;
            if (!enabled || logPath == null) return;
            try
            {
                SettingsFile.VerifyPath(logPath);
                var file = new FileInfo(logPath);
                if (!file.Exists || file.Length > 65536) return;
                foreach (string line in File.ReadAllLines(logPath))
                {
                    if (line.Length == 0 || line.Length > 2048) continue;
                    if (entries.Count == Capacity) entries.Dequeue();
                    entries.Enqueue(line);
                }
            }
            catch (IOException ex) { LogError(ex); }
            catch (UnauthorizedAccessException ex) { LogError(ex); }
        }

        // Called from the refresh timer, outside the input callback, and at exit.
        internal void Flush()
        {
            if (!dirty || logPath == null) return;
            dirty = false;
            try
            {
                SettingsFile.VerifyPath(logPath);
                if (enabled) SettingsFile.WriteLines(logPath, entries);
                else if (File.Exists(logPath)) File.Delete(logPath);
            }
            catch (IOException ex) { LogError(ex); }
            catch (UnauthorizedAccessException ex) { LogError(ex); }
        }

        private void LogError(Exception error)
        {
            if (report != null) report("无法读写便携目录中的深按日志。" + error.Message);
        }

        internal bool Enabled
        {
            get { return enabled; }
            set
            {
                enabled = value;
                if (enabled) return;
                entries.Clear();
                CancelPending();
                dirty = true;
                Flush();
            }
        }

        internal int Count { get { return entries.Count; } }
        internal bool HasPending { get { return recognizedAt != DateTime.MinValue; } }

        internal void Begin(int tick)
        {
            CancelPending();
            if (!enabled) return;
            recordingPress = true;
            downTick = tick;
        }

        internal void Recognize(int tick)
        {
            if (!recordingPress) return;
            deepTick = tick;
            recognizedAt = DateTime.Now;
        }

        internal void Complete(int tick, string location, int peak, string endReason, string summary)
        {
            if (HasPending)
            {
                uint toDeep = unchecked((uint)(deepTick - downTick));
                uint duration = unchecked((uint)(tick - deepTick));
                if (entries.Count == Capacity) entries.Dequeue();
                dirty = true;
                entries.Enqueue(string.Format("{0:yyyy-MM-dd HH:mm:ss}  {1}，压力峰值 {2}。按下后 {3} ms 识别深按。{4}（重按后 {5} ms）。{6}",
                    recognizedAt, location, peak, toDeep, endReason, duration, summary));
            }
            CancelPending();
        }

        internal void CancelPending()
        {
            recordingPress = false;
            downTick = deepTick = 0;
            recognizedAt = DateTime.MinValue;
        }

        internal string[] ToArray() { return entries.ToArray(); }
    }
}
