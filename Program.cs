using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using CsvHelper;
using CsvHelper.Configuration;
using GuardiumSupportFinder;

namespace GuardiumLookup
{
    class Program
    {
        private const string GithubApiUrl = "https://api.github.com/repos/IBM/guardium-supported-datasources/contents/consolidation-script2/data/input";

        static async Task Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string inputPath = Path.Combine(baseDir, "inputs");
            if (!Directory.Exists(inputPath)) Directory.CreateDirectory(inputPath);

            // ASCII Art & Header
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine(@"
   ______                         _ _                 
  / ____|                        | (_)                
 | |  __ _   _  ____ _ _ __  __| |_ _   _ _ __ ___  
 | | |_ | | | |/ _  | '__|/ _  | | | | | | '_ ` _ \ 
 | |__| | |_| | (_| | |  | (_| | | | |_| | | | | | |
  \______|____|\__,_|_|   \__,_|_|_|\__,_|_| |_| |_|
                                                    
  Datasource Support Finder
  --------------------------------------------------
            ");
            Console.ResetColor();

            Console.WriteLine("=== Guardium Support Finder ===");

            Console.Write("\nUpdate files from GitHub? (Y/N): ");
            if (Console.ReadLine()?.ToLower() == "y") await UpdateFiles(inputPath);

            while (true)
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("\n[1] Summary List (File-based)");
                Console.WriteLine("[2] Detailed List (Table)");
                Console.ResetColor();
                Console.Write("Select Mode (Type 'exit' to quit): ");
                string mode = Console.ReadLine()?.Trim();

                if (mode?.ToLower() == "exit") break;
                if (mode != "1" && mode != "2") continue;

                Console.Write("Database Name (e.g., ms sql): ");
                string dbNameSearch = Console.ReadLine()?.Trim().ToLower();
                if (string.IsNullOrEmpty(dbNameSearch)) continue;

                Console.Write("DB Version Filter (Type 'all' for all): ");
                string dbVerFilter = Console.ReadLine()?.Trim().ToLower();

                Console.Write("OS Version Filter (Type 'all' for all): ");
                string osVerFilter = Console.ReadLine()?.Trim().ToLower();

                SearchInFiles(inputPath, dbNameSearch, mode, dbVerFilter, osVerFilter);
            }
        }

        static void SearchInFiles(string folder, string term, string mode, string dbFilter, string osFilter)
        {
            var files = Directory.GetFiles(folder, "*.csv");
            var allMatches = new List<SupportRecord>();

            var config = new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                PrepareHeaderForMatch = args => args.Header?.Trim().ToLower().Replace("ï»¿", "") ?? "",
                MissingFieldFound = null,
                HeaderValidated = null
            };

            foreach (var file in files)
            {
                try
                {
                    using var reader = new StreamReader(file);
                    using var csv = new CsvReader(reader, config);
                    csv.Read();
                    csv.ReadHeader();
                    var headers = csv.HeaderRecord;

                    while (csv.Read())
                    {
                        string dbName = GetAnyField(csv, headers, "databasename", "datasource", "db_type").Trim();
                        string dbVer = GetAnyField(csv, headers, "databaseversion", "datasource_version", "dbversion").Trim();
                        string osVer = GetAnyField(csv, headers, "osversion", "os_version", "osname", "platform").Trim();

                        bool dbNameMatch = dbName.ToLower().Contains(term);

                        bool dbVerMatch = dbFilter == "all" ||
                                         string.IsNullOrWhiteSpace(dbVer) ||
                                         dbVer.ToLower().Contains("all") ||
                                         dbVer.ToLower().Contains(dbFilter);

                        bool osVerMatch = osFilter == "all" ||
                                         string.IsNullOrWhiteSpace(osVer) ||
                                         osVer.ToLower().Contains("all") ||
                                         osVer.ToLower().Contains(osFilter);

                        if (dbNameMatch && dbVerMatch && osVerMatch)
                        {
                            allMatches.Add(new SupportRecord
                            {
                                File = Path.GetFileName(file),
                                DbName = string.IsNullOrWhiteSpace(dbName) ? term : dbName,
                                DbVer = string.IsNullOrWhiteSpace(dbVer) ? "All" : dbVer,
                                GrdVer = GetAnyField(csv, headers, "guardiumversion", "guardium_version", "gdp_type").Trim(),
                                OsVer = string.IsNullOrWhiteSpace(osVer) ? "All" : osVer
                            });
                        }
                    }
                }
                catch { }
            }

            if (!allMatches.Any())
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("\n(!) No records found matching the criteria.");
                Console.ResetColor();
                return;
            }

            if (mode == "1")
            {
                var fileGroups = allMatches.GroupBy(m => m.File).OrderBy(g => g.Key);
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine($"\n--- SUMMARY REPORT: {term.ToUpper()} ---");
                Console.ResetColor();

                foreach (var group in fileGroups)
                {
                    Console.ForegroundColor = ConsoleColor.White;
                    Console.WriteLine($"\n[SOURCE: {group.Key}]");
                    Console.ResetColor();
                    Console.WriteLine($"Grd Versions   : {FormatList(group.Select(x => x.GrdVer))}");
                    Console.WriteLine($"Supported DB   : {FormatList(group.Select(x => x.DbVer))}");
                    Console.WriteLine($"Platform/OS    : {FormatList(group.Select(x => x.OsVer))}");
                    Console.WriteLine(new string('-', 60));
                }
            }
            else
            {
                var grouped = allMatches
                    .GroupBy(m => new { m.File, m.DbName, m.DbVer, m.OsVer })
                    .Select(g => new {
                        g.Key.File,
                        g.Key.DbName,
                        g.Key.DbVer,
                        g.Key.OsVer,
                        GrdVersions = FormatList(g.Select(x => x.GrdVer))
                    })
                    .OrderBy(x => x.File).ToList();

                int[] widths = { 20, 20, 25, 25, 35 };
                string[] headersArr = { "Source File", "DB Name", "DB Version", "Grd Version", "OS Version" };
                PrintTable(grouped.Select(x => new string[] { x.File, x.DbName, x.DbVer, x.GrdVersions, x.OsVer }).ToList(), widths, headersArr);
            }
        }

        static string FormatList(IEnumerable<string> list) =>
            string.Join(", ", list.Where(s => !string.IsNullOrEmpty(s)).Distinct());

        static void PrintTable(List<string[]> data, int[] widths, string[] headers)
        {
            string line = "+" + string.Join("+", widths.Select(w => new string('-', w + 2))) + "+";
            Console.WriteLine("\n" + line);
            PrintRow(headers, widths);
            Console.WriteLine(line);
            foreach (var row in data)
            {
                PrintRow(row, widths);
                Console.WriteLine(line);
            }
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"\n>>> {data.Count} records listed.");
            Console.ResetColor();
        }

        static void PrintRow(string[] columns, int[] widths)
        {
            var wrappedColumns = columns.Select((text, i) => WrapText(text, widths[i])).ToList();
            int maxLines = wrappedColumns.Max(c => c.Count);
            for (int lineIndex = 0; lineIndex < maxLines; lineIndex++)
            {
                for (int colIndex = 0; colIndex < columns.Length; colIndex++)
                {
                    string text = lineIndex < wrappedColumns[colIndex].Count ? wrappedColumns[colIndex][lineIndex] : "";
                    Console.Write($"| {text.PadRight(widths[colIndex])} ");
                }
                Console.WriteLine("|");
            }
        }

        static List<string> WrapText(string text, int width)
        {
            if (string.IsNullOrEmpty(text)) return new List<string> { "" };
            var lines = new List<string>();
            for (int i = 0; i < text.Length; i += width)
                lines.Add(text.Substring(i, Math.Min(width, text.Length - i)));
            return lines;
        }

        static string GetAnyField(CsvReader csv, string[] headers, params string[] keywords)
        {
            foreach (var key in keywords)
            {
                var match = headers.FirstOrDefault(h => h.ToLower().Equals(key) || h.ToLower().Contains(key));
                if (match != null) return csv.GetField(match) ?? "";
            }
            return "";
        }

        static async Task UpdateFiles(string folder)
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", "Guardium-Scanner");
            try
            {
                var response = await client.GetStringAsync(GithubApiUrl);
                using var json = JsonDocument.Parse(response);
                foreach (var el in json.RootElement.EnumerateArray())
                {
                    string n = el.GetProperty("name").GetString();
                    if (n != null && n.EndsWith(".csv"))
                    {
                        var d = await client.GetByteArrayAsync(el.GetProperty("download_url").GetString());
                        await File.WriteAllBytesAsync(Path.Combine(folder, n), d);
                        Console.WriteLine($"{n} updated successfully.");
                    }
                }
            }
            catch (Exception ex) { Console.WriteLine("Error: " + ex.Message); }
        }
    }
}