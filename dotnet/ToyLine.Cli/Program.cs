using System;
using System.Globalization;
using ToyLine.Core;

namespace ToyLine.Cli
{
    public static class Program
    {
        private const string Usage =
@"Toy Line CLI (core " + CoreInfo.Version + @")

  help    this text

Commands arrive with the tasks that need them (sim in M0-T5).";

        public static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            string command = args.Length > 0 ? args[0] : "help";
            switch (command)
            {
                case "help":
                case "--help":
                case "-h":
                    Console.WriteLine(Usage);
                    return 0;
                default:
                    Console.Error.WriteLine("Unknown command: " + command);
                    Console.Error.WriteLine(Usage);
                    return 1;
            }
        }
    }
}
