using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace VotingSystemLauncher
{
    class Program
    {
        private static readonly List<Process> SpawnedProcesses = new List<Process>();
        private static bool _cleaningUp = false;

        [DllImport("Kernel32")]
        private static extern bool SetConsoleCtrlHandler(HandlerRoutine handler, bool add);
        private delegate bool HandlerRoutine(int ctrlType);
        private static HandlerRoutine _ctrlHandler;

        static int Main(string[] args)
        {
            Console.Title = "Decentralized Voting System Launcher";
            _ctrlHandler = new HandlerRoutine(OnConsoleCtrl);
            SetConsoleCtrlHandler(_ctrlHandler, true);
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Cleanup();

            try
            {
                string projectRoot = FindProjectRoot();
                if (projectRoot == null)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("ERROR: Could not locate project root (index.js and Database_API not found).");
                    Console.ResetColor();
                    Console.WriteLine("Press any key to exit...");
                    Console.ReadKey(true);
                    return 1;
                }

                SetupEnvironmentPath();

                PrintBanner();
                Console.WriteLine("Project Root: " + projectRoot);
                Console.WriteLine();

                // 1. Ganache (Port 7545)
                if (IsPortOpen("127.0.0.1", 7545))
                {
                    WriteOk("[1/4] Connected to existing Ganache on http://127.0.0.1:7545");
                }
                else
                {
                    WriteStep("[1/4] Starting Ganache on port 7545 (visible window for live transactions)...");
                    var ganacheProc = StartWindowedCmd(
                        projectRoot,
                        "Ganache Blockchain - Port 7545",
                        "npx ganache --port 7545 --networkId 5777 --wallet.deterministic"
                    );
                    SpawnedProcesses.Add(ganacheProc);

                    if (!WaitForPort("127.0.0.1", 7545, 25000))
                    {
                        WriteErr("ERROR: Ganache did not start on port 7545 within 25 seconds.");
                        WaitBeforeExit();
                        return 1;
                    }
                    WriteOk("      Ganache is running on http://127.0.0.1:7545");
                }

                // 2. Smart Contract Deployment Check
                WriteStep("[2/4] Checking Voting smart contract deployment on Ganache...");
                if (!IsContractDeployed(projectRoot, "http://127.0.0.1:7545"))
                {
                    WriteStep("      Deploying Voting smart contract to Ganache (npx truffle migrate --reset)...");
                    int migrateCode = RunCommandSync(projectRoot, "npx truffle migrate --reset");
                    if (migrateCode != 0)
                    {
                        WriteErr("ERROR: Smart contract migration failed (exit code " + migrateCode + ").");
                        WaitBeforeExit();
                        return 1;
                    }
                    WriteOk("      Voting smart contract deployed.");
                }
                else
                {
                    WriteOk("      Voting smart contract is already deployed on Ganache.");
                }

                // 3. FastAPI Database Server (Port 8000)
                string dbApiDir = Path.Combine(projectRoot, "Database_API");
                if (IsPortOpen("127.0.0.1", 8000))
                {
                    WriteOk("[3/4] Database API already running on http://127.0.0.1:8000");
                }
                else
                {
                    WriteStep("[3/4] Starting FastAPI Database API on port 8000...");
                    var apiProc = StartHiddenProcess(
                        dbApiDir,
                        "python",
                        "-m uvicorn main:app --host 127.0.0.1 --port 8000"
                    );
                    SpawnedProcesses.Add(apiProc);

                    if (!WaitForPort("127.0.0.1", 8000, 20000))
                    {
                        WriteErr("ERROR: FastAPI Database API did not start on port 8000 within 20 seconds.");
                        WaitBeforeExit();
                        return 1;
                    }
                    WriteOk("      Database API is running on http://127.0.0.1:8000");
                }

                // 4. Express Web App (Port 8080)
                if (IsPortOpen("127.0.0.1", 8080))
                {
                    WriteOk("[4/4] Web Application already running on http://localhost:8080");
                }
                else
                {
                    WriteStep("[4/4] Starting Express Web App on port 8080...");
                    var webProc = StartHiddenProcess(
                        projectRoot,
                        "node",
                        "index.js"
                    );
                    SpawnedProcesses.Add(webProc);

                    if (!WaitForPort("127.0.0.1", 8080, 15000))
                    {
                        WriteErr("ERROR: Express Web App did not start on port 8080 within 15 seconds.");
                        WaitBeforeExit();
                        return 1;
                    }
                    WriteOk("      Web Application is running on http://localhost:8080");
                }

                Console.WriteLine();
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("==================================================");
                Console.WriteLine(" All services are running!");
                Console.WriteLine("==================================================");
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine(" Web Application : http://localhost:8080");
                Console.WriteLine(" Database API    : http://127.0.0.1:8000");
                Console.WriteLine(" Ganache RPC     : http://127.0.0.1:7545");
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine();
                Console.WriteLine(" Default Test Accounts:");
                Console.ResetColor();
                Console.WriteLine("   Admin : voter_id = admin,  password = admin123");
                Console.WriteLine("   User  : voter_id = voter1, password = password123");
                Console.WriteLine("   User  : voter_id = voter2, password = password123");
                Console.WriteLine();

                // Open browser
                WriteStep("Opening http://localhost:8080 in your default browser...");
                Process.Start(new ProcessStartInfo("http://localhost:8080") { UseShellExecute = true });

                Console.WriteLine();
                if (SpawnedProcesses.Count > 0)
                {
                    Console.WriteLine("Keep this window open while using the app.");
                    Console.WriteLine("Press [Q] or close this window to stop the services started by this launcher.");
                    while (true)
                    {
                        var key = Console.ReadKey(true);
                        if (key.Key == ConsoleKey.Q || key.Key == ConsoleKey.Escape)
                        {
                            break;
                        }
                    }
                }
                else
                {
                    Console.WriteLine("All services were already running externally. Press any key to close this launcher.");
                    Console.ReadKey(true);
                }

                return 0;
            }
            catch (Exception ex)
            {
                WriteErr("Unexpected error: " + ex.Message);
                WaitBeforeExit();
                return 1;
            }
            finally
            {
                Cleanup();
            }
        }

        private static bool OnConsoleCtrl(int ctrlType)
        {
            Cleanup();
            return false;
        }

        private static void Cleanup()
        {
            if (_cleaningUp) return;
            _cleaningUp = true;

            foreach (var proc in SpawnedProcesses)
            {
                try
                {
                    if (proc != null && !proc.HasExited)
                    {
                        KillProcessTree(proc.Id);
                    }
                }
                catch { }
            }
        }

        private static void KillProcessTree(int pid)
        {
            try
            {
                var killer = Process.Start(new ProcessStartInfo
                {
                    FileName = "taskkill",
                    Arguments = "/PID " + pid + " /T /F",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                });
                if (killer != null) killer.WaitForExit(3000);
            }
            catch { }
        }

        private static string FindProjectRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            for (int i = 0; i < 4; i++)
            {
                if (File.Exists(Path.Combine(dir, "index.js")) &&
                    Directory.Exists(Path.Combine(dir, "Database_API")))
                {
                    return dir;
                }
                var parent = Directory.GetParent(dir);
                if (parent == null) break;
                dir = parent.FullName;
            }
            return null;
        }

        private static void SetupEnvironmentPath()
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidatePaths = new string[]
            {
                Path.Combine(localApp, @"Programs\Python\Python311\Scripts"),
                Path.Combine(localApp, @"Programs\Python\Python311"),
                Path.Combine(localApp, @"Programs\nodejs")
            };

            string currentPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            var additions = new List<string>();
            foreach (string p in candidatePaths)
            {
                if (Directory.Exists(p) && currentPath.IndexOf(p, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    additions.Add(p);
                }
            }
            if (additions.Count > 0)
            {
                Environment.SetEnvironmentVariable("PATH", string.Join(";", additions) + ";" + currentPath);
            }
        }

        private static bool IsPortOpen(string host, int port)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var result = client.BeginConnect(host, port, null, null);
                    bool success = result.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(400));
                    if (!success) return false;
                    client.EndConnect(result);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool WaitForPort(string host, int port, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (IsPortOpen(host, port)) return true;
                Thread.Sleep(400);
            }
            return false;
        }

        private static bool IsContractDeployed(string projectRoot, string rpcUrl)
        {
            try
            {
                string artifactPath = Path.Combine(projectRoot, @"build\contracts\Voting.json");
                if (!File.Exists(artifactPath)) return false;

                string json = File.ReadAllText(artifactPath, Encoding.UTF8);
                // Find network "5777" address
                var match = Regex.Match(json, "\"5777\"\\s*:\\s*\\{[^}]*?\"address\"\\s*:\\s*\"(0x[0-9a-fA-F]{40})\"", RegexOptions.Singleline);
                if (!match.Success) return false;

                string address = match.Groups[1].Value;
                string payload = "{\"jsonrpc\":\"2.0\",\"method\":\"eth_getCode\",\"params\":[\"" + address + "\",\"latest\"],\"id\":1}";

                var req = (HttpWebRequest)WebRequest.Create(rpcUrl);
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 3000;
                byte[] bytes = Encoding.UTF8.GetBytes(payload);
                using (var reqStream = req.GetRequestStream())
                {
                    reqStream.Write(bytes, 0, bytes.Length);
                }
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                {
                    string respText = reader.ReadToEnd();
                    var codeMatch = Regex.Match(respText, "\"result\"\\s*:\\s*\"([^\"]+)\"");
                    if (!codeMatch.Success) return false;
                    string code = codeMatch.Groups[1].Value;
                    return !string.IsNullOrEmpty(code) && code != "0x" && code != "0x0" && code.Length > 4;
                }
            }
            catch
            {
                return false;
            }
        }

        private static int RunCommandSync(string workingDir, string command)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c " + command,
                WorkingDirectory = workingDir,
                UseShellExecute = false
            };
            using (var proc = Process.Start(psi))
            {
                proc.WaitForExit();
                return proc.ExitCode;
            }
        }

        private static Process StartWindowedCmd(string workingDir, string title, string command)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/k title " + title + " && " + command,
                WorkingDirectory = workingDir,
                UseShellExecute = true
            };
            return Process.Start(psi);
        }

        private static Process StartHiddenProcess(string workingDir, string fileName, string arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            return Process.Start(psi);
        }

        private static void PrintBanner()
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("==================================================");
            Console.WriteLine("   Decentralized Voting System (Ethereum + Web)   ");
            Console.WriteLine("==================================================");
            Console.ResetColor();
        }

        private static void WriteStep(string msg)
        {
            Console.ForegroundColor = ConsoleColor.White;
            Console.WriteLine(msg);
            Console.ResetColor();
        }

        private static void WriteOk(string msg)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine(msg);
            Console.ResetColor();
        }

        private static void WriteErr(string msg)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine(msg);
            Console.ResetColor();
        }

        private static void WaitBeforeExit()
        {
            Console.WriteLine();
            Console.WriteLine("Press any key to exit...");
            Console.ReadKey(true);
        }
    }
}
