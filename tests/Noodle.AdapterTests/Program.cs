using System;
using System.IO;
using System.Reflection;

namespace Noodle.AdapterTests
{
    internal static class Program
    {
        private static int Main()
        {
            // Run only the geometry adapters. Keep game assemblies in the installation.
            string managed = Environment.GetEnvironmentVariable("CSII_MANAGEDPATH");
            if (string.IsNullOrWhiteSpace(managed) || !File.Exists(Path.Combine(managed, "Game.dll")))
            {
                Console.Error.WriteLine("Set CSII_MANAGEDPATH to the game's Cities2_Data/Managed directory.");
                return 1;
            }
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            {
                string path = Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            };

            try
            {
                LaneTests.Run();
                TransitionTests.Run();
                DrawTests.Run();
                JunctionGradeTests.Run();
                SessionTests.Run();
                CutTests.Run();
                StructureTests.Run();
                DrivingTests.Run();
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
        }

        internal static void Check(bool result, string name)
        {
            if (!result) throw new InvalidOperationException("FAIL " + name);
            Console.WriteLine("PASS " + name);
        }
    }
}
