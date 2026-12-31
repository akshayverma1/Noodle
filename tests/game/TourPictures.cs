// Optional, developer-only shots of the in-game viewport. No user input
// is replayed while the automated practice tour is visiting the bookmarks.
using System;
using System.IO;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private string pictures;
        private float logoStart;

        // Time the live UI independently of frame rate. Advance only one
        // step per frame so screenshot requests finish before a UI change.
        private void RunLogoPictures()
        {
            if (frame < 80) { frame++; return; }
            float now = UnityEngine.Time.realtimeSinceStartup;
            float elapsed = now - logoStart;
            void Command(string action)
            {
                tool.Command(action);
                logoStart = UnityEngine.Time.realtimeSinceStartup;
                frame++;
            }
            void Capture(float delay, string name, bool toolbar = false)
            {
                if (elapsed < delay) return;
                if (tool.ToolbarOnly != toolbar || tool.Active == toolbar || !toolbar && tool.Design.Mode != WorkMode.Connect)
                    throw new Exception("Unexpected Noodle state for " + name);
                Mod.Log.Info($"Logo {name} at {elapsed:F3}s");
                UnityEngine.ScreenCapture.CaptureScreenshot(Path.Combine(pictures, name + ".png"));
                frame++;
            }
            switch (frame)
            {
                case 80:
                    pictures = Directory.CreateDirectory(Path.Combine(PictureFolder(), "Logo")).FullName;
                    Command("open");
                    break;
                case 81: Capture(.35f, "01-toolbar", true); break;
                case 82: Capture(1.2f, "02-toolbar", true); break;
                case 83: Capture(3.2f, "03-toolbar", true); break;
                case 84: Command("connect"); break;
                case 85: Capture(.35f, "04-panel"); break;
                case 86: Capture(1.2f, "05-panel"); break;
                case 87: Capture(3.2f, "06-panel"); break;
                case 88: Command("cancel"); break;
                case 89:
                    if (elapsed < .8f) return;
                    if (tool.Active || tool.ToolbarOnly) throw new Exception("Noodle did not close");
                    Command("open");
                    break;
                case 90:
                    if (elapsed >= .2f) Command("connect");
                    break;
                case 91: Capture(.55f, "07-reopened"); break;
                case 92: Capture(1.4f, "08-reopened"); break;
                case 93: Command("site"); break;
                case 94:
                    if (elapsed < .85f) return;
                    if (!tool.Active || tool.Design.Mode != WorkMode.Site)
                        throw new Exception("AI panel did not open");
                    UnityEngine.ScreenCapture.CaptureScreenshot(Path.Combine(PictureFolder(), "AI.png"));
                    frame++;
                    break;
                case 95:
                    Mod.Log.Info("PASS logo");
                    frame = 500;
                    quitAt = now + 3;
                    break;
            }
        }

        private void BeginTourPictures()
        {
            if (!Has("Pictures") || !roundTrip || !Requested()) return;
            pictures = Directory.CreateDirectory(Path.Combine(PictureFolder(), "Tour")).FullName;
            tool.ShowTestPreview = true;
        }

        private static string PictureFolder()
        {
            string copy = Environment.GetEnvironmentVariable("NOODLE_TEST_COPY");
            if (string.IsNullOrEmpty(copy) || !Path.IsPathRooted(copy) || Path.GetFileName(copy) != "TestCity.bin")
                throw new Exception("Missing test copy folder");
            var run = new DirectoryInfo(Path.GetDirectoryName(copy));
            const string prefix = "NoodleSmoke-";
            if (!run.Name.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(run.Name.Substring(prefix.Length), "N", out _) ||
                run.Parent?.Name != "sessions" || run.Parent.Parent?.Name != "artifacts")
                throw new Exception("Unexpected tour directory");
            return run.FullName;
        }

        private void ShowTourView(string name)
        {
            if (pictures == null) return;
            bool profile = name == "loop" || name == "smooth" || name == "crest" || name == "dip" || name == "together";
            if (tool.Advanced != (name == "offset" || name == "curve")) tool.Command("advanced");
            bool comb = name == "smooth" || name == "loop" || name == "together";
            if (tool.Profiles != profile) tool.Command("profiles");
            if (tool.Comb != comb) tool.Command("comb");
        }

        private void SaveTourView(string name)
        {
            if (pictures == null) return;
            switch (name)
            {
                case "loop": case "under": case "together": case "entry-mid":
                case "smooth": case "crest": case "dip": case "curve": case "tangent": case "draw": case "balance":
                case "five": case "divide": case "merge": case "angled":
                case "move": case "bend-exit": case "offset":
                    UnityEngine.ScreenCapture.CaptureScreenshot(Path.Combine(pictures, name + ".png"));
                    break;
            }
        }
    }

    public sealed partial class ConnectTool
    {
        internal bool ShowTestPreview;
        internal void DrawTestPreview()
        {
            if (plan == null || frames < 2) return;
            var buffer = overlay.GetBuffer(out var writers);
            writers.Complete();
            if (Drawing)
            {
                PreviewOverlay.DrawSketch(buffer, Draft, DrawType(Draft), CombHeight(Draft.Path), CursorFraction, NativeBlend());
                for (int i = 0; i < Draft.Count; i++)
                {
                    var p = Draft.Position(i);
                    DrawGrip(buffer, p, GripSize(p), i == 0, Draft[i].Attached, false, false);
                }
                return;
            }
            if (Design.Active)
            {
                if (Design.Pick == null) return;
                if (Design.CopyBeside)
                    PreviewOverlay.DrawSelection(buffer, Design, null, null, false, CombHeight(Design.Path), CursorFraction);
                PreviewOverlay.DrawNetwork(buffer, Design, Design.Pick, CombHeight(Design.Path), CursorFraction,
                    Highways, NativeBlend(), copy: plan);
            }
            else PreviewOverlay.Draw(buffer, Session, null, CombHeight(DisplayPath), CursorFraction, DisplayPath,
                null, Connector, null, NativeBlend(), plan);
            DrawHandles(buffer);
        }
    }
}
