// Optional, developer-only shots of the in-game viewport. No user input
// is replayed while the automated practice tour is visiting the bookmarks.
using System;
using System.IO;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private string pictures;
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
                PreviewOverlay.DrawSketch(buffer, Draft, DrawType(Draft), CombHeight(Draft.Path), CursorFraction, true);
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
                PreviewOverlay.DrawNetwork(buffer, Design, Design.Pick, CombHeight(Design.Path), CursorFraction,
                    Highways, true);
            }
            else PreviewOverlay.Draw(buffer, Session, null, CombHeight(DisplayPath), CursorFraction, DisplayPath,
                null, Connector, null, true, false, plan);
            DrawHandles(buffer);
        }
    }
}
