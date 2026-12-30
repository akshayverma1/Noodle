using System;
using System.Collections;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Noodle.Mod
{
    // Local, single-consumer mailbox. As in Auto Detailer, the stdio process owns
    // MCP and the game owns ECS. File renames publish complete messages only.
    internal sealed class LocalMailbox
    {
        private readonly string root = Path.Combine(Application.persistentDataPath, "ModsData", "Noodle", "Mcp");
        internal readonly string City = Guid.NewGuid().ToString("N");
        private string id;
        private long deadline;
        private float next;
        private IEnumerator task;
        internal JObject Result { get; private set; }
        internal string CapturePath => Path.Combine(root, id + ".png");
        internal bool Current => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < deadline &&
            !File.Exists(Path.Combine(root, id + ".cancel"));

        internal void Tick(Func<JObject, IEnumerator> run)
        {
            try
            {
                if (task == null)
                {
                    if (Time.realtimeSinceStartup < next) return;
                    next = Time.realtimeSinceStartup + .25f;
                    if (!Directory.Exists(root)) return;
                    string path = null;
                    foreach (var candidate in Directory.EnumerateFiles(root, "*.request"))
                        if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(candidate), "N", out _))
                        { path = candidate; break; }
                    if (path == null) return;
                    string body;
                    try
                    {
                        if (new FileInfo(path).Length > 1024 * 1024) throw new IOException("Plan exceeds 1 MB.");
                        body = File.ReadAllText(path);
                    }
                    finally { File.Delete(path); }
                    var request = JObject.Parse(body);
                    id = Path.GetFileNameWithoutExtension(path);
                    if ((string)request["id"] != id) { id = null; return; }
                    deadline = (long)request["deadline"];
                    Result = new JObject { ["city"] = City };
                    if (!Current) { Finish("The request expired."); return; }
                    if ((string)request["action"] != "survey" && (string)request["action"] != "locate" && (string)request["city"] != City)
                        throw new InvalidOperationException("Survey the loaded city again before continuing.");
                    task = run(request);
                }
                if (!Current) throw new OperationCanceledException("Planner request expired or was cancelled. Survey again before retrying.");
                if (!task.MoveNext()) Finish();
            }
            catch (Exception ex)
            {
                if (!(ex is InvalidOperationException)) Mod.Log.Warn("Planner: " + ex);
                Finish(ex.Message);
            }
        }

        internal void Finish(string error = null)
        {
            var current = task;
            task = null;
            try
            {
                (current as IDisposable)?.Dispose();
                if (id == null || Result == null) return;
                string cancel = Path.Combine(root, id + ".cancel");
                if (!Current)
                {
                    if (File.Exists(cancel)) File.Delete(cancel);
                    return;
                }
                if (error != null) Result["error"] = error;
                var target = Path.Combine(root, id + ".json");
                File.WriteAllText(target + ".tmp", Result.ToString(Formatting.None));
                File.Move(target + ".tmp", target);
                next = 0;
            }
            catch (Exception ex) { Mod.Log.Warn("Planner reply failed: " + ex.Message); }
            finally { id = null; Result = null; }
        }
    }
}
