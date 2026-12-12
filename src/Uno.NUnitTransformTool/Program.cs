#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Transactions;
using System.Xml;
using Mono.Cecil;
using Mono.Collections.Generic;

namespace Uno.ReferenceImplComparer
{
	partial class Program
	{
		static int Main(string[] args)
		{
			switch (args[0])
			{
				case "list-failed":
					return ListFailedTests(args[1], args[2], report: args.Skip(3).Contains("--report"));
				case "fail-empty":
					return FailOnEmptyResults(args[1]);
			}

			return 0;
		}

		private static int FailOnEmptyResults(string inputFile)
		{
			// The app produces no results file when it fails to start or crashes.
			if (!File.Exists(inputFile))
			{
				Console.WriteLine($"The test results file {inputFile} does not exist");
				return 1;
			}

			var doc = new XmlDocument();
			doc.LoadXml(File.ReadAllText(inputFile));

			var allNodes = doc.SelectNodes("//test-case");

			var isEmpty = allNodes?.Count == 0;

			if (isEmpty)
			{
				Console.WriteLine($"The test results file {inputFile} does not contain any results");
			}
			else
			{
				Console.WriteLine($"The test results file {inputFile} contains {allNodes?.Count} results");
			}

			return isEmpty ? 1 : 0;
		}

		private static int ListFailedTests(string inputFile, string outputFile, bool report)
		{
			var doc = new XmlDocument();
			doc.LoadXml(File.ReadAllText(inputFile));

			var failedNodes = doc.SelectNodes("//test-case[@result='Failed']")!;

			var failedTests = new List<string>();
			// One annotation per failed case: parameterized cases keep their arguments, so each one is told apart.
			var annotated = new HashSet<string>();
			foreach (var failedNode in failedNodes.OfType<XmlElement>())
			{
				var name = failedNode.GetAttribute("fullname");

				if (report && annotated.Add(name) && annotated.Count <= MaxAnnotations)
				{
					AnnotateFailedTest(name, failedNode.SelectSingleNode("failure/message")?.InnerText);
				}

				// This is used to remove the test parameters from the test name, which are not used by the nunit-console runner.
				var simpleName = SimpleNameRegex().Replace(name, "");

				// A failed [TestCleanup] is reported as "<test> Cleanup", which no filter matches; retry the test it ran after.
				simpleName = CleanupSuffixRegex().Replace(simpleName, "");

				failedTests.Add(simpleName);
			}

			// Parameterized cases collapse onto the same name once the arguments are stripped, so the
			// same test would otherwise be listed -- and re-run -- once per failing case.
			var distinctTests = failedTests.Distinct().ToList();

			// Reported before the sentinel is appended, so the count is the number of real failures,
			// and named so the retry decision can be made from this log even when the results file
			// never reached PublishTestResults.
			Console.WriteLine($"Found {distinctTests.Count} failed tests in {inputFile}.");

			if (annotated.Count > MaxAnnotations)
			{
				Annotate($"{annotated.Count - MaxAnnotations} more failed test case(s); see the Tests tab.");
			}

			if (report && distinctTests.Count > 0)
			{
				FailStep();
			}

			foreach (var failedTest in distinctTests)
			{
				Console.WriteLine($"  {failedTest}");
			}

			// Add a dummy line to be used to rerun the test running in case 
			// tests get canceled. This condition happens when running nunit-console
			// and the retry attribute which markes runners as cancelled and fails any
			// subsequent test.
			distinctTests.Add("invalid-test-for-retry");

			File.WriteAllText(outputFile, string.Join(" | ", distinctTests));

			return 0;
		}

		// With --report, Azure Pipelines turns these into GitHub check annotations, so the failed tests are the only
		// errors on the PR's check: the step fails through task.complete rather than an exit code, and the
		// PublishTestResults steps no longer fail on failed tests.
		private const int MaxAnnotations = 20;

		private static void AnnotateFailedTest(string name, string? message)
		{
			var firstLine = message?.Trim().Split('\n', 2)[0].Trim() ?? "";
			if (firstLine.Length > 300)
			{
				var cut = char.IsHighSurrogate(firstLine[299]) ? 299 : 300;
				firstLine = firstLine[..cut] + "...";
			}

			Annotate(string.IsNullOrEmpty(firstLine) ? $"Failed: {name}" : $"Failed: {name}: {firstLine}");
		}

		private static bool IsAzurePipelines
			=> string.Equals(Environment.GetEnvironmentVariable("TF_BUILD"), "True", StringComparison.OrdinalIgnoreCase);

		// A first run that a re-run step will judge only warns, and leaves the verdict to that step.
		private static bool IsRerunPending
			=> Environment.GetEnvironmentVariable("UNO_HARNESS_RERUN_PENDING") == "true"
				&& Environment.GetEnvironmentVariable("UITEST_ALLOW_RERUN") == "true";

		private static void FailStep()
		{
			if (IsAzurePipelines && !IsRerunPending)
			{
				Console.WriteLine("##vso[task.complete result=Failed;]Failed tests");
			}
		}

		private static void Annotate(string text)
		{
			if (!IsAzurePipelines)
			{
				return;
			}

			var type = IsRerunPending ? "warning" : "error";

			var escaped = text.Replace("%", "%AZP25").Replace("\r", "%0D").Replace("\n", "%0A");
			Console.WriteLine($"##vso[task.logissue type={type}]{escaped}");
		}

		[GeneratedRegex(@"\(([^)]*)\)")]
		private static partial Regex SimpleNameRegex();

		[GeneratedRegex(@" Cleanup$")]
		private static partial Regex CleanupSuffixRegex();
	}
}
