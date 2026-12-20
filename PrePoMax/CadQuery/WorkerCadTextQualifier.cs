// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CaeGlobals;
using CaeJob;
using CaeMesh;

namespace PrePoMax
{
    // Qualifies CAD texts in the worker process: NetGenMesher.exe CAD_QUALIFY <list file> <out file> <timeout s>.
    // The list file holds the path of one .brep file per line (UTF-8). The worker writes the line
    // "CAD_QUALIFY <count>" into the out file before it reads anything, then reads every file with the reader of the
    // kernel under the time limit and appends, flushed after each file, "<number>\t<OK|FAIL>\t<message>" with the
    // 1-based number of the file in the list; on stdout it prints "CAD_QUALIFY <number> of <count>: <path>" before
    // each file. The worker ends itself after a file that takes longer than the time limit (FAIL "timeout after <s>
    // s", exit 3) or meets an access violation (FAIL, exit 4); the files after it are given to a new run. When the
    // answers stop after an OK or there are none, the worker died or was ended while reading the first file without
    // an answer: that file fails, and the files after it are given to a new run
    internal class WorkerCadTextQualifier : ICadTextQualifier
    {
        // Variables                                                                                                                
        public const string Command = "CAD_QUALIFY";
        public const int TimeLimitPerFileS = 60;
        private readonly Controller _controller;


        // Constructor                                                                                                              
        public WorkerCadTextQualifier(Controller controller)
        {
            _controller = controller;
        }


        // Methods                                                                                                                  
        public string[] Qualify(string[] brepTexts)
        {
            string listFileName = _controller.GetCadWorkerFileName(".qlist");
            if (listFileName == null) throw new CaeException("CAD geometry cannot be qualified without a work directory.");
            //
            string baseFileName = Path.ChangeExtension(listFileName, null);
            string[] errors = new string[brepTexts.Length];
            string[] fileNames = new string[brepTexts.Length];
            string outFileName = baseFileName + ".qout";
            UTF8Encoding encoding = new UTF8Encoding(false);
            try
            {
                for (int i = 0; i < brepTexts.Length; i++)
                {
                    fileNames[i] = baseFileName + "_q" + (i + 1) + ".brep";
                    File.WriteAllText(fileNames[i], brepTexts[i], encoding);
                }
                //
                List<int> remaining = Enumerable.Range(0, brepTexts.Length).ToList();
                while (remaining.Count > 0)
                {
                    File.WriteAllLines(listFileName, remaining.Select(index => fileNames[index]), encoding);
                    if (File.Exists(outFileName)) File.Delete(outFileName);
                    string argument = Command + " \"" + listFileName.ToUTF8() + "\" \"" + outFileName.ToUTF8() + "\" " +
                                      TimeLimitPerFileS.ToString(CultureInfo.InvariantCulture);
                    JobStatus jobStatus = _controller.RunCadQualifier("CadQualify", argument);
                    if (jobStatus == JobStatus.Killed)
                        throw new CaeException("The qualification of CAD geometry for the geometry kernel was cancelled.");
                    //
                    bool started;
                    int lastAnswered;
                    Dictionary<int, string> answers = ReadAnswers(outFileName, out started, out lastAnswered);
                    if (!started)
                        throw new CaeException("The geometry kernel worker does not qualify CAD geometry (" + Command +
                                               " ended with the status " + jobStatus + ").");
                    //
                    List<int> unanswered = new List<int>();
                    for (int i = 0; i < remaining.Count; i++)
                    {
                        string answer;
                        if (answers.TryGetValue(i + 1, out answer)) errors[remaining[i]] = answer;
                        else unanswered.Add(remaining[i]);
                    }
                    if (unanswered.Count == 0) break;
                    // A run that answered none of its files is blamed on the first, so the loop always ends
                    bool stoppedAtFailure = lastAnswered >= 1 && lastAnswered <= remaining.Count &&
                                            answers[lastAnswered] != null && unanswered.Count < remaining.Count;
                    if (!stoppedAtFailure)
                    {
                        errors[unanswered[0]] = "the worker ended while reading it, with the status " + jobStatus;
                        unanswered.RemoveAt(0);
                    }
                    remaining = unanswered;
                }
                return errors;
            }
            finally
            {
                DeleteFiles(fileNames.Concat(new string[] { listFileName, outFileName }));
            }
        }
        // number -> null for OK, else the message
        private static Dictionary<int, string> ReadAnswers(string outFileName, out bool started, out int lastAnswered)
        {
            Dictionary<int, string> answers = new Dictionary<int, string>();
            started = false;
            lastAnswered = 0;
            if (!File.Exists(outFileName)) return answers;
            foreach (string line in File.ReadAllLines(outFileName, Encoding.UTF8))
            {
                if (line.StartsWith(Command + " ", StringComparison.Ordinal))
                {
                    started = true;
                    continue;
                }
                string[] fields = line.Split('\t');
                int number;
                if (fields.Length < 2 || !int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture,
                                                        out number)) continue;
                string message = fields.Length > 2 ? fields[2].Trim() : "";
                if (fields[1].Trim() == "OK") answers[number] = null;
                else answers[number] = message.Length > 0 ? message : "the worker could not read it";
                lastAnswered = number;
            }
            return answers;
        }
        private static void DeleteFiles(IEnumerable<string> fileNames)
        {
            foreach (string fileName in fileNames)
            {
                try
                {
                    if (fileName != null && File.Exists(fileName)) File.Delete(fileName);
                }
                catch
                {
                }
            }
        }
    }
}
