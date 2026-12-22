// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using CaeGlobals;
using CommandLine;
using CommandLine.Text;
using PrePoMax.Python;
using PrePoMax.Python.Journal;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrePoMax
{
    static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();
        //
        [DllImport("kernel32.dll")]
        static extern bool AttachConsole(int dwProcessId);
        private const int ATTACH_PARENT_PROCESS = -1;
        //
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int nStdHandle);
        [DllImport("kernel32.dll")]
        private static extern bool SetStdHandle(int nStdHandle, IntPtr hHandle);
        private const int STD_OUTPUT_HANDLE = -11;
        private const int STD_ERROR_HANDLE = -12;
        //
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);
        //
        [DllImport("kernel32.dll")]
        private static extern bool SetConsoleCtrlHandler(ConsoleCtrlHandler handler, bool add);
        private delegate bool ConsoleCtrlHandler(int controlType);
        private const int CTRL_C_EVENT = 0;
        private const int CTRL_BREAK_EVENT = 1;
        // Another process cancels the run by setting the event named with this prefix and the id of this process
        public const string CancelEventNamePrefix = "PrePoMax.Cancel.";
        //
        private static FrmMain _mainForm;
        private static CommandLineOptions _cmdOptions;
        private static string _jitProfileFileName;
        private static Mutex _sharedHistoryFileClaim;
        private const string DroppedHistoryFileSuffix = ".dropped";
        private const string SessionHistoryFileTag = ".session-";
        private static System.Threading.Timer _timeoutTimer;
        private static ConsoleCtrlHandler _consoleCtrlHandler;
        private static EventWaitHandle _cancelEvent;
        private static int _isFinishing;
        private static int _isCancelled;
        private static int _numberOfConsoleCancels;
        private static System.Threading.Timer _cancelGracePeriodTimer;
        private const int CancelGracePeriodMilliseconds = 30000;
        private const string ConsoleHostExtension = ".com";
        //
        //[DllImport("kernel32.dll")]
        //static extern bool FreeConsole();
        //[DllImport("user32.dll")]
        //private static extern bool SetProcessDPIAware();
        //
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            // DPI
            //if (Environment.OSVersion.Version.Major >= 6) SetProcessDPIAware();
            AttachToParentConsole();
            Console.WriteLine("");
            //
            SetCultureAndLanguage();
            //
            SetObjectSerializer();
            // Parse
            if (args != null && args.Length == 1 && File.Exists(args[0])) args = new string[] { "-f", args[0] };
            //
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-r0" || args[i] == "-r1" || args[i] == "-r2" || args[i] == "-r3") args[i] = "-" + args[i];
            }
            var parserResult = Parser.Default.ParseArguments<CommandLineOptions>(args);
            //
            if (parserResult.Value != null) Run(parserResult.Value, string.Join(" ", args));
            else Finish(GetParserExitCode(parserResult), null);
            //
            return;
        }
        // The files of older versions, written by the binary formatter, are read by the legacy import only
        private static void SetObjectSerializer()
        {
            ObjectSerializer.LegacyReader = LegacyImport.LegacyReader.Read;
        }
        private static void AttachToParentConsole()
        {
            // PrePoMax.com, the console host, has its standard handles and returns at the first check. Windows gives
            // no console handles to PrePoMax.exe, a window subsystem process, so it joins the console it was started
            // from. A redirected handle is inherited and must survive the attach, which replaces the standard
            // handles. Nothing may use System.Console before this runs - the writers are created on first use and
            // would bind to the handles that are replaced here.
            IntPtr standardOutput = GetStdHandle(STD_OUTPUT_HANDLE);
            IntPtr standardError = GetStdHandle(STD_ERROR_HANDLE);
            //
            if (standardOutput != IntPtr.Zero && standardError != IntPtr.Zero) return;
            if (!AttachConsole(ATTACH_PARENT_PROCESS)) return;
            //
            if (standardOutput != IntPtr.Zero) SetStdHandle(STD_OUTPUT_HANDLE, standardOutput);
            if (standardError != IntPtr.Zero) SetStdHandle(STD_ERROR_HANDLE, standardError);
        }
        // Multicore JIT: the methods the profile of the last start lists are compiled on another core before this start
        // calls them, and the methods this start compiles are recorded; StopJitProfile writes them. A batch run and a
        // session without a window, which may run next to the user's, use no profile, since the runtime reads the
        // profile it records and may write it at any shutdown. A session records into a copy of its own, which
        // replaces the shared profile at once when it is written, so that sessions starting together do not write the
        // same file
        private static void StartJitProfile(CommandLineOptions cmdOptions)
        {
            if (cmdOptions.GetIsBatchMode() || cmdOptions.GetIsHiddenAutomationSession()) return;
            //
            string folder = Tools.GetStartupPath();
            string profileFileName = Globals.JitProfileFileName + "." + Process.GetCurrentProcess().Id;
            try
            {
                string sharedProfile = Path.Combine(folder, Globals.JitProfileFileName);
                if (File.Exists(sharedProfile))
                {
                    string profile = Path.Combine(folder, profileFileName);
                    File.Copy(sharedProfile, profile, true);
                    File.SetAttributes(profile, File.GetAttributes(profile) & ~FileAttributes.ReadOnly);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return;
            }
            _jitProfileFileName = profileFileName;
            ProfileOptimization.SetProfileRoot(folder);
            ProfileOptimization.StartProfile(profileFileName);
        }
        // Called once the start is over; the write and the replacement run on another thread. A read-only shared profile is
        // not replaced, and the copies of sessions that ended before they wrote theirs are deleted one by one
        public static void StopJitProfile()
        {
            string profileFileName = _jitProfileFileName;
            if (profileFileName == null) return;
            _jitProfileFileName = null;
            //
            Task.Run(() =>
            {
                ProfileOptimization.StartProfile(null);
                string folder = Tools.GetStartupPath();
                string profile = Path.Combine(folder, profileFileName);
                try
                {
                    if (File.Exists(profile)) File.Move(profile, Path.Combine(folder, Globals.JitProfileFileName), true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    DeleteJitProfileCopy(profile);
                }
                //
                string[] copies;
                try
                {
                    copies = Directory.GetFiles(folder, Globals.JitProfileFileName + ".*");
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return;
                }
                if (copies.Length == 0) return;
                //
                HashSet<int> runningProcessIds = GetRunningProcessIds();
                foreach (string copy in copies)
                {
                    int processId;
                    if (int.TryParse(Path.GetExtension(copy).TrimStart('.'), out processId) &&
                        !runningProcessIds.Contains(processId))
                        DeleteJitProfileCopy(copy);
                }
            });
        }
        // A session that ends before its start is over, closed early or stopped by an error, has recorded too little to
        // replace the shared profile; its copy is deleted rather than left for the next start
        private static void DiscardJitProfile()
        {
            string profileFileName = _jitProfileFileName;
            if (profileFileName == null) return;
            _jitProfileFileName = null;
            //
            DeleteJitProfileCopy(Path.Combine(Tools.GetStartupPath(), profileFileName));
        }
        // A copy made of a read-only profile by an earlier version is read-only as well
        private static void DeleteJitProfileCopy(string fileName)
        {
            try
            {
                if (!File.Exists(fileName)) return;
                File.SetAttributes(fileName, File.GetAttributes(fileName) & ~FileAttributes.ReadOnly);
                File.Delete(fileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
        // Asking for a process that ended throws, which stops a debugger at every start; a listed process is taken as
        // running, also one that cannot be asked
        private static HashSet<int> GetRunningProcessIds()
        {
            HashSet<int> processIds = new HashSet<int>();
            foreach (Process process in Process.GetProcesses())
            {
                using (process) processIds.Add(process.Id);
            }
            return processIds;
        }
        // The recovery file of one session at a time is the shared history file next to the executable; a session started
        // next to a running one would offer to recover the running session's file and then write over it and delete it.
        // The claim is held until the process ends, also by a crash, so the next start still finds the file to recover
        public static bool TryClaimSharedHistoryFile()
        {
            if (_sharedHistoryFileClaim != null) return true;
            //
            byte[] folderHash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Tools.GetStartupPath().ToLowerInvariant()));
            string name = "Global\\PrePoMax.History." + Convert.ToHexString(folderHash);
            Mutex claim = null;
            try
            {
                claim = new Mutex(false, name);
                bool claimed;
                try
                {
                    claimed = claim.WaitOne(0);
                }
                catch (AbandonedMutexException)
                {
                    claimed = true;
                }
                if (claimed)
                {
                    _sharedHistoryFileClaim = claim;
                    return true;
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException ||
                                       ex is WaitHandleCannotBeOpenedException) { }
            //
            claim?.Dispose();
            return false;
        }
        // A session that keeps a history file of its own, history.session-<process id>.pmh, deletes it when it closes; a
        // crashed or a killed one leaves it. They are found, newest first, only by the session that claims the shared history
        // file, so that two sessions never recover the same file, and the file of a session that still runs, with or without
        // a window, is left alone. A process id that another program took over in the meantime does not keep a file. Other
        // files named history.<something>.pmh, the user's own copies among them, are not touched
        public static string GetSessionHistoryFileName(int processId)
        {
            return Path.GetFileNameWithoutExtension(Globals.HistoryFileName) + SessionHistoryFileTag + processId +
                   Path.GetExtension(Globals.HistoryFileName);
        }
        public static string[] GetHistoryFilesOfEndedSessions()
        {
            if (_sharedHistoryFileClaim == null) return new string[0];
            //
            string extension = Path.GetExtension(Globals.HistoryFileName);
            string prefix = Path.GetFileNameWithoutExtension(Globals.HistoryFileName) + SessionHistoryFileTag;
            string pattern = prefix + "*" + extension;
            string[] fileNames;
            try
            {
                fileNames = Directory.GetFiles(Tools.GetStartupPath(), pattern);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new string[0];
            }
            //
            int processId;
            string processIdText;
            List<string> endedSessionFileNames = new List<string>();
            HashSet<int> sessionProcessIds = GetRunningSessionProcessIds();
            foreach (string fileName in fileNames)
            {
                if (!string.Equals(Path.GetExtension(fileName), extension, StringComparison.OrdinalIgnoreCase)) continue;
                //
                processIdText = Path.GetFileNameWithoutExtension(fileName);
                if (!processIdText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                processIdText = processIdText.Substring(prefix.Length);
                if (processIdText.Length == 0 || !processIdText.All(char.IsAsciiDigit)) continue;
                if (!int.TryParse(processIdText, out processId) || processId <= 0 || sessionProcessIds.Contains(processId))
                    continue;
                // A file dropped before is not offered again; its deletion is tried once more
                if (File.Exists(fileName + DroppedHistoryFileSuffix)) DropHistoryFileOfEndedSession(fileName, true);
                else endedSessionFileNames.Add(fileName);
            }
            DeleteMarksOfDeletedHistoryFiles(pattern + DroppedHistoryFileSuffix);
            DeleteOpeningHistoryFilesOfEndedSessions(prefix, extension, sessionProcessIds);
            return endedSessionFileNames.OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
        }
        // The history of a file an ended session was opening is never offered; it is deleted under the rule that decides
        // which history files of ended sessions are offered
        private static void DeleteOpeningHistoryFilesOfEndedSessions(string prefix, string extension,
                                                                     HashSet<int> sessionProcessIds)
        {
            string[] fileNames;
            try
            {
                fileNames = Directory.GetFiles(Tools.GetStartupPath(), prefix + "*" + extension +
                                                                       Globals.OpeningHistoryFileSuffix);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return;
            }
            //
            int processId;
            string processIdText;
            foreach (string fileName in fileNames)
            {
                if (!fileName.EndsWith(extension + Globals.OpeningHistoryFileSuffix, StringComparison.OrdinalIgnoreCase))
                    continue;
                //
                processIdText = Path.GetFileName(fileName);
                processIdText = processIdText.Substring(0, processIdText.Length - extension.Length -
                                                           Globals.OpeningHistoryFileSuffix.Length);
                if (!processIdText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                processIdText = processIdText.Substring(prefix.Length);
                if (processIdText.Length == 0 || !processIdText.All(char.IsAsciiDigit)) continue;
                if (!int.TryParse(processIdText, out processId) || processId <= 0 || sessionProcessIds.Contains(processId))
                    continue;
                //
                DeleteOpeningHistoryFile(fileName.Substring(0, fileName.Length - Globals.OpeningHistoryFileSuffix.Length));
            }
        }
        // What a session ended during an open left beside the history file it used
        public static void DeleteOpeningHistoryFile(string historyFileName)
        {
            try
            {
                string fileName = historyFileName + Globals.OpeningHistoryFileSuffix;
                if (File.Exists(fileName)) File.Delete(fileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
        // The history file of an ended session that was declined, recovered or holds nothing to recover is deleted, also
        // when it is read only. One the user answered for that cannot be deleted, being locked, say, is marked, so that it
        // is not offered again; one that was not offered is only tried again at the next start
        public static void DropHistoryFileOfEndedSession(string fileName, bool markWhenNotDeleted)
        {
            string markFileName = fileName + DroppedHistoryFileSuffix;
            try
            {
                if (File.Exists(fileName))
                {
                    FileAttributes attributes = File.GetAttributes(fileName);
                    if ((attributes & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(fileName, attributes & ~FileAttributes.ReadOnly);
                    File.Delete(fileName);
                }
                File.Delete(markFileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                if (!markWhenNotDeleted) return;
                try
                {
                    if (!File.Exists(markFileName)) File.WriteAllBytes(markFileName, new byte[0]);
                }
                catch (Exception markEx) when (markEx is IOException || markEx is UnauthorizedAccessException) { }
            }
        }
        private static void DeleteMarksOfDeletedHistoryFiles(string markPattern)
        {
            try
            {
                foreach (string markFileName in Directory.GetFiles(Tools.GetStartupPath(), markPattern))
                {
                    string fileName = markFileName.Substring(0, markFileName.Length - DroppedHistoryFileSuffix.Length);
                    if (!File.Exists(fileName)) File.Delete(markFileName);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
        private static HashSet<int> GetRunningSessionProcessIds()
        {
            string sessionProcessName;
            using (Process current = Process.GetCurrentProcess()) sessionProcessName = GetSessionProcessName(current);
            //
            HashSet<int> processIds = new HashSet<int>();
            foreach (string processName in new string[] { sessionProcessName, sessionProcessName + ConsoleHostExtension })
            {
                foreach (Process process in Process.GetProcessesByName(processName))
                {
                    using (process) processIds.Add(process.Id);
                }
            }
            return processIds;
        }
        // A session started with PrePoMax.com has the process name PrePoMax.com, one started with PrePoMax.exe PrePoMax
        public static string GetSessionProcessName(Process process)
        {
            string processName = process.ProcessName;
            if (processName.EndsWith(ConsoleHostExtension, StringComparison.OrdinalIgnoreCase))
                processName = processName.Substring(0, processName.Length - ConsoleHostExtension.Length);
            return processName;
        }
        private static void SetCultureAndLanguage()
        {
            Globals.SystemCulture = System.Globalization.CultureInfo.CurrentCulture;
            //
            System.Globalization.CultureInfo ci =
                (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
            ci.NumberFormat.NumberGroupSeparator = "";
            //
            System.Threading.Thread.CurrentThread.CurrentCulture = ci;           // This thread
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = ci;   // All feature threads
            //
            System.Threading.Thread.CurrentThread.CurrentUICulture = ci;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = ci;
            // Set MessageBoxButtons to English defaults
            MessageBoxManager.OK = "OK";
            MessageBoxManager.Cancel = "Cancel";
            MessageBoxManager.Abort = "Abort";
            MessageBoxManager.Retry = "Retry";
            MessageBoxManager.Ignore = "Ignore";
            MessageBoxManager.Yes = "Yes";
            MessageBoxManager.No = "No";
            MessageBoxManager.Register();
        }
        private static void Run(CommandLineOptions cmdOptions, string arguments)
        {
            try
            {
                _cmdOptions = cmdOptions;
                StartJitProfile(cmdOptions);
                // Show values
                string values = CommandLineOptions.GetValuesAsString(cmdOptions);
                if (values != null) Console.WriteLine(values);
                // Check for errors - the report location is not known yet, so no report is written
                string cmdError = CommandLineOptions.CheckForErrors(cmdOptions);
                if (cmdError != null)
                {
                    Console.WriteLine("----------Error---------------");
                    Console.WriteLine(cmdError);
                    Console.WriteLine("----------Finished------------");
                    Console.WriteLine("Process finished with errors.");
                    Console.WriteLine("");
                    //
                    ExitProcess(ExitCodeEnum.OptionError);
                }
                // Unattended run contract
                BatchRunReport.Initialize(cmdOptions, arguments);
                SettingsContainer.OverrideFileName = cmdOptions.SettingsFileName;
                SettingsContainer.IsSaveDisabled = cmdOptions.GetIsSettingsSaveDisabled();
                StartTimeoutTimer(cmdOptions);
                StartCancelListener();
                //
                // The storage plans are built while the main form is created, so that the first file read finds them
                Task.Run(() => PmxClassPlan.CreateAll());
                // So are the types of the units, which the first model the start creates would otherwise wait for
                UnitSystem.StartUnitTypesInitialization();
                // So is the file to open, unless it is regenerated
                if (cmdOptions.RegenerationFileName == null) Controller.StartPmxFileRead(cmdOptions.FileName);
                //
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // The forms are laid out for what .NET Framework gives: no DPI awareness and the default font of the
                // system, Microsoft Sans Serif 8.25 pt, where .NET has Segoe UI 9 pt
                // Trial: PREPOMAX_DPI = SystemAware, PerMonitorV2 or DpiUnaware chooses the mode without a new build
                HighDpiMode highDpiMode;
                if (!Enum.TryParse(Environment.GetEnvironmentVariable("PREPOMAX_DPI"), true, out highDpiMode))
                    highDpiMode = HighDpiMode.DpiUnaware;
                Application.SetHighDpiMode(highDpiMode);
                Application.SetDefaultFont(System.Drawing.SystemFonts.DefaultFont);
                Application.AddMessageFilter(new UserControls.NoBeepMessageFilter());
                //
                // The graphics are checked while the main form is built, which takes about as long; the check is waited
                // for before the form is run, which creates the 3D view
                Task graphicsCheck = Task.Run(() => vtkControl.Native.VtkNativeLibrary.EnsureOpenGL());
                //
                using (FrmMain mainForm = new FrmMain(cmdOptions))
                {
                    _mainForm = mainForm;
                    CheckGraphics(graphicsCheck, mainForm, cmdOptions);
                    //
                    if (cmdOptions.ShowGui == "No")   // must be here
                    {
                        // Form.ShowParams returns SW_SHOWMINIMIZED for a minimized window before it considers
                        // ShowWithoutActivation, and that show command takes the foreground; a window placed off
                        // screen is shown with SW_SHOWNOACTIVATE and never steals focus from the user
                        mainForm.StartPosition = FormStartPosition.Manual;
                        mainForm.Location = new System.Drawing.Point(-32000, -32000);
                        mainForm.ShowInTaskbar = false;
                    }
                    Application.ThreadException += Application_ThreadException;
                    Application.Run(mainForm);
                    // A run that kept its window open after its script or regeneration failed still ends with
                    // the code of that failure
                    Exception batchPhaseError = mainForm.BatchPhaseError;
                    if (batchPhaseError != null) FinishedWithException(batchPhaseError);
                    //
                    Console.WriteLine("----------Finished------------");
                    Console.WriteLine("Process finished successfully.");
                    Console.WriteLine("");
                    //
                    Finish(ExitCodeEnum.Ok, null);
                }
            }
            catch (Exception ex)
            {
                FinishedWithException(ex);
            }
        }
        // A graphics driver without OpenGL 3.2 crashes VTK when the main form embeds the 3D view
        private static void CheckGraphics(Task graphicsCheck, FrmMain mainForm, CommandLineOptions cmdOptions)
        {
            try
            {
                graphicsCheck.GetAwaiter().GetResult();
            }
            catch (vtkControl.Native.VtkNativeException ex)
            {
                mainForm.CloseSplash();
                if (cmdOptions.ShowGui != "No")
                    MessageBox.Show(ex.Message, "PrePoMax", MessageBoxButtons.OK, MessageBoxIcon.Error);
                throw;
            }
        }
        private static void Application_ThreadException(object sender, ThreadExceptionEventArgs e)
        {
            FinishedWithException(e.Exception);
        }
        private static void FinishedWithException(Exception ex)
        {
            Console.WriteLine("----------Error---------------");
            Console.WriteLine(ex.Message);
            Console.WriteLine("----------Finished------------");
            Console.WriteLine("Process finished with errors.");
            Console.WriteLine("");
            //
            Finish(GetExitCode(ex), ex);
        }
        // The run ends once, whichever of the end of the application, the time limit and a cancel gets here first;
        // a later one waits for the process to be terminated by the first
        private static void Finish(ExitCodeEnum exitCode, Exception exception)
        {
            if (!TryClaimFinish()) Thread.Sleep(System.Threading.Timeout.Infinite);
            //
            FinishClaimed(exitCode, exception);
        }
        private static bool TryClaimFinish()
        {
            return Interlocked.Exchange(ref _isFinishing, 1) == 0;
        }
        private static void FinishClaimed(ExitCodeEnum exitCode, Exception exception)
        {
            StopTimeoutTimer();
            // The journal is written first, so the report can say whether it was
            Controller controller = GetController();
            string journalError;
            bool isJournalWritten = WriteSessionJournal(controller, out journalError);
            //
            BatchRunReport report = BatchRunReport.Current;
            if (report != null)
            {
                report.SetJournalResult(isJournalWritten, journalError);
                report.Write(exitCode, exception, controller);
            }
            //
            ExitProcess(exitCode);
        }
        private static bool WriteSessionJournal(Controller controller, out string error)
        {
            error = null;
            if (_cmdOptions == null || _cmdOptions.JournalFileName == null) return false;
            //
            if (controller == null)
            {
                error = "The application ended before it had a model to journal.";
                Console.WriteLine("The session journal was not written: " + error);
                return false;
            }
            //
            try
            {
                string source = _cmdOptions.FileName != null ? _cmdOptions.FileName : _cmdOptions.RegenerationFileName;
                PythonJournalReport journalReport =
                    PythonJournalExporter.Export(controller.GetActiveCommands(), _cmdOptions.JournalFileName, source,
                                                 controller.Settings.Meshing.NumOfSplitFaces,
                                                 controller.Settings.GetWorkDirectory());
                Console.WriteLine(journalReport.GetSummary());
                foreach (string refusal in journalReport.Refusals) Console.WriteLine("   Not emitted: " + refusal);
                return true;
            }
            catch (Exception ex)
            {
                // The journal is a record of the run, so failing to write it must not change its outcome
                error = ex.Message;
                Console.WriteLine("The session journal was not written: " + ex.Message);
                return false;
            }
        }
        private static void ExitProcess(ExitCodeEnum exitCode)
        {
            DiscardJitProfile();
            // A process remains running after the application exits, so it is terminated with an explicit exit code
            Environment.ExitCode = (int)exitCode;
            TerminateProcess(GetCurrentProcess(), (uint)exitCode);
        }
        private static Controller GetController()
        {
            if (_mainForm == null) return null;
            //
            try
            {
                return _mainForm.Controller;
            }
            catch
            {
                // The report must not fail because the form was already disposed
                return null;
            }
        }
        // A refused prompt is the code only when the refusal is what ended the run. A script may catch a refusal
        // and fail later for a reason of its own, which is a script error like any other
        private static ExitCodeEnum GetExitCode(Exception ex)
        {
            Exception current = ex;
            while (current != null)
            {
                if (current is PromptRefusedException) return ExitCodeEnum.PromptRefused;
                current = current.InnerException;
            }
            //
            current = ex;
            while (current != null)
            {
                if (current is PythonScriptException)
                {
                    if (IsRefusalTheFinalPythonError(current.Message)) return ExitCodeEnum.PromptRefused;
                    return ExitCodeEnum.ScriptError;
                }
                if (current is Rpc.RpcStartException) return ExitCodeEnum.OptionError;
                current = current.InnerException;
            }
            // A regeneration collects the errors of its commands as text and goes on, so the first of them is
            // what made it fail
            Controller controller = GetController();
            List<string> errors = controller == null ? null : controller.GetCommandCollectionErrors();
            if (errors != null && errors.Count > 0 && errors[0] != null &&
                errors[0].Contains(PromptRefusedException.RefusalText))
                return ExitCodeEnum.PromptRefused;
            //
            return ExitCodeEnum.ModelError;
        }
        // A prompt refused inside a Python script does not survive as a typed exception, because the Python runtime
        // carries the traceback as text. The exception the script ended with is the last one the text shows: the
        // lines after the frames of its last traceback, which a chained exception prints after the ones before it
        private static bool IsRefusalTheFinalPythonError(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            //
            const string tracebackHeader = "Traceback (most recent call last):";
            int start = error.LastIndexOf(tracebackHeader, StringComparison.Ordinal);
            if (start < 0) return error.Contains(PromptRefusedException.RefusalText);
            //
            string[] lines = error.Substring(start + tracebackHeader.Length).Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0 || char.IsWhiteSpace(lines[i][0])) continue;
                // The first line that is not a frame opens the exception
                return string.Join("\n", lines, i, lines.Length - i).Contains(PromptRefusedException.RefusalText);
            }
            return false;
        }
        private static ExitCodeEnum GetParserExitCode(ParserResult<CommandLineOptions> parserResult)
        {
            NotParsed<CommandLineOptions> notParsed = parserResult as NotParsed<CommandLineOptions>;
            if (notParsed != null)
            {
                foreach (Error error in notParsed.Errors)
                {
                    // Printing the help or the version text is not a failure
                    if (error.Tag == ErrorType.HelpRequestedError || error.Tag == ErrorType.HelpVerbRequestedError ||
                        error.Tag == ErrorType.VersionRequestedError)
                        return ExitCodeEnum.Ok;
                }
            }
            //
            return ExitCodeEnum.OptionError;
        }
        private static void StartTimeoutTimer(CommandLineOptions cmdOptions)
        {
            if (cmdOptions.Timeout <= 0) return;
            //
            _timeoutTimer = new System.Threading.Timer(OnTimeoutElapsed, null, (long)cmdOptions.Timeout * 1000,
                                                       System.Threading.Timeout.Infinite);
        }
        // The time limit covers the batch phase of a run; a run that goes on as an ordinary session stops it
        public static void StopTimeoutTimer()
        {
            System.Threading.Timer timer = _timeoutTimer;
            _timeoutTimer = null;
            if (timer != null) timer.Dispose();
        }
        // Ctrl+C reaches this process through its console, and another process cancels it by setting the event named
        // after this process. Either ends the run the way the time limit does, so the journal and the report are
        // written; the process is terminated when that has not ended after a grace period, or at once on a second
        // Ctrl+C
        private static void StartCancelListener()
        {
            try
            {
                _cancelEvent = new EventWaitHandle(false, EventResetMode.ManualReset,
                                                   CancelEventNamePrefix + Process.GetCurrentProcess().Id);
                ThreadPool.RegisterWaitForSingleObject(_cancelEvent, OnCancelSignaled, null,
                                                       System.Threading.Timeout.Infinite, true);
            }
            catch (Exception ex)
            {
                Console.WriteLine("A cancel through the cancel event is not possible: " + ex.Message);
            }
            _consoleCtrlHandler = OnConsoleCtrl;
            SetConsoleCtrlHandler(_consoleCtrlHandler, true);
        }
        private static bool OnConsoleCtrl(int controlType)
        {
            if (controlType != CTRL_C_EVENT && controlType != CTRL_BREAK_EVENT) return false;
            //
            if (Interlocked.Increment(ref _numberOfConsoleCancels) > 1) TerminateCancelled();
            else Console.Error.WriteLine("Cancelling - press Ctrl+C again to stop PrePoMax at once.");
            ThreadPool.QueueUserWorkItem(delegate (object state) { Cancel(); });
            return true;
        }
        private static void OnCancelSignaled(object state, bool timedOut)
        {
            Cancel();
        }
        private static void Cancel()
        {
            if (Interlocked.Exchange(ref _isCancelled, 1) == 1) return;
            //
            _cancelGracePeriodTimer = new System.Threading.Timer(delegate (object state) { TerminateCancelled(); }, null,
                                                                 CancelGracePeriodMilliseconds,
                                                                 System.Threading.Timeout.Infinite);
            // The end is claimed before the analyses are killed: a script that ends because its analysis was killed
            // would otherwise finish first, with the code of its own failure. A run already finishing keeps its code
            if (!TryClaimFinish()) return;
            //
            string message = "The run was cancelled with Ctrl+C.";
            Console.WriteLine("----------Cancelled-----------");
            Console.WriteLine(message);
            Console.WriteLine("----------Finished------------");
            Console.WriteLine("Process finished with errors.");
            Console.WriteLine("");
            //
            try
            {
                Controller controller = GetController();
                if (controller != null) controller.KillAllJobs();
            }
            catch
            {
                // Best effort - the process is terminated in any case
            }
            //
            FinishClaimed(ExitCodeEnum.Cancelled, new CaeException(message));
        }
        private static void TerminateCancelled()
        {
            TerminateProcess(GetCurrentProcess(), (uint)ExitCodeEnum.Cancelled);
        }
        private static void OnTimeoutElapsed(object state)
        {
            if (!TryClaimFinish()) return;
            //
            string message = "The run exceeded the time limit of " + _cmdOptions.Timeout + " s.";
            Console.WriteLine("----------Timeout-------------");
            Console.WriteLine(message);
            Console.WriteLine("----------Finished------------");
            Console.WriteLine("Process finished with errors.");
            Console.WriteLine("");
            // Kill the running analyses so that no solver process is left behind
            try
            {
                Controller controller = GetController();
                if (controller != null) controller.KillAllJobs();
            }
            catch
            {
                // The watchdog is best effort - the process is terminated in any case
            }
            //
            FinishClaimed(ExitCodeEnum.TimedOut, new CaeException(message));
        }

        //private static bool IsWindowsApplication()
        //{
        //    return GetConsoleWindow() == IntPtr.Zero;
        //}
    }
}

