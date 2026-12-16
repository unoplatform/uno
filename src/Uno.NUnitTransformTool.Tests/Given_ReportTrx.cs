using System.Security;
using AwesomeAssertions;
using Uno.ReferenceImplComparer;

namespace Uno.NUnitTransformTool.Tests;

[TestClass]
public class Given_ReportTrx
{
	private const string ErrorPrefix = "##vso[task.logissue type=error]";

	private string _directory = "";

	[TestInitialize]
	public void Initialize() => _directory = Directory.CreateTempSubdirectory("report-trx").FullName;

	[TestCleanup]
	public void Cleanup() => Directory.Delete(_directory, recursive: true);

	[TestMethod]
	public void When_Test_Failed_Then_Annotated_With_Class_Name()
	{
		WriteTrx("a.trx", new Test("Sample.Given_A", "When_Passes", "Passed"), new Test("Sample.Given_A", "When_Fails (1,2)", Message: "Expected 1.\nActual 2."));

		var (exitCode, annotations) = Run();

		exitCode.Should().Be(0);
		annotations.Should().Equal("Failed: Sample.Given_A.When_Fails (1,2): Expected 1.");
	}

	[TestMethod]
	public void When_Name_Already_Has_Class_Then_Not_Repeated()
	{
		WriteTrx("a.trx", new Test("Sample.Given_A", "Sample.Given_A.When_Fails"));

		Run().Annotations.Should().Equal("Failed: Sample.Given_A.When_Fails");
	}

	[TestMethod]
	public void When_Test_Threw_Then_Annotation_Has_The_Exception()
	{
		WriteTrx("a.trx", new Test("Sample.Given_A", "When_Throws", Message: "Test method Sample.Given_A.When_Throws threw exception: \nSystem.InvalidOperationException: Boom"));

		Run().Annotations.Should().Equal("Failed: Sample.Given_A.When_Throws: System.InvalidOperationException: Boom");
	}

	[TestMethod]
	public void When_Same_Test_Failed_In_Several_Files_Then_Annotated_Once()
	{
		WriteTrx("a.trx", new Test("Sample.Given_A", "When_Fails"));
		WriteTrx("nested/b.trx", new Test("Sample.Given_A", "When_Fails"), new Test("Sample.Given_B", "When_Fails"));

		Run().Annotations.Should().Equal("Failed: Sample.Given_A.When_Fails", "Failed: Sample.Given_B.When_Fails");
	}

	[TestMethod]
	public void When_Too_Many_Failures_Then_Capped()
	{
		WriteTrx("a.trx", [.. Enumerable.Range(0, Program.MaxAnnotations + 3).Select(i => new Test("Sample.Given_A", $"When_{i}"))]);

		var (exitCode, annotations) = Run();

		exitCode.Should().Be(0);
		annotations.Should().HaveCount(Program.MaxAnnotations + 1);
		annotations[^1].Should().StartWith("3 more failed test case(s)");
	}

	[TestMethod]
	public void When_Nothing_Failed_Then_Returns_1()
	{
		WriteTrx("a.trx", new Test("Sample.Given_A", "When_Passes", "Passed"), new Test("Sample.Given_A", "When_Skipped", "NotExecuted"));

		var (exitCode, annotations) = Run();

		exitCode.Should().Be(1, "the pipeline step then keeps the exit code of the test run");
		annotations.Should().BeEmpty();
	}

	[TestMethod]
	public void When_No_Results_Then_Returns_1()
	{
		Run().ExitCode.Should().Be(1);
		Run(Path.Combine(_directory, "missing")).ExitCode.Should().Be(1);
	}

	[TestMethod]
	public void When_File_Is_Truncated_Then_Others_Are_Still_Reported()
	{
		File.WriteAllText(Path.Combine(_directory, "a.trx"), "<TestRun><Results>");
		WriteTrx("b.trx", new Test("Sample.Given_A", "When_Fails"));

		var (exitCode, annotations) = Run();

		exitCode.Should().Be(0);
		annotations.Should().Equal("Failed: Sample.Given_A.When_Fails");
	}

	// The console is redirected so that Azure Pipelines doesn't pick up these annotations as real ones.
	private (int ExitCode, string[] Annotations) Run(string? directory = null)
	{
		var variables = new Dictionary<string, string?>
		{
			["TF_BUILD"] = "True",
			["UNO_HARNESS_RERUN_PENDING"] = null,
		};
		var previous = variables.Keys.ToDictionary(name => name, Environment.GetEnvironmentVariable);
		var console = Console.Out;
		using var output = new StringWriter();
		try
		{
			SetVariables(variables);
			Console.SetOut(output);

			var exitCode = Program.ReportFailedTrxTests(directory ?? _directory);

			return (exitCode, [.. output.ToString().Split('\n')
				.Where(line => line.StartsWith(ErrorPrefix, StringComparison.Ordinal))
				.Select(line => line[ErrorPrefix.Length..].TrimEnd())]);
		}
		finally
		{
			Console.SetOut(console);
			SetVariables(previous);
		}
	}

	private static void SetVariables(Dictionary<string, string?> variables)
	{
		foreach (var (name, value) in variables)
		{
			Environment.SetEnvironmentVariable(name, value);
		}
	}

	private void WriteTrx(string fileName, params Test[] tests)
	{
		var results = tests.Select((test, i) =>
			$"""<UnitTestResult testId="{i}" testName="{SecurityElement.Escape(test.Name)}" outcome="{test.Outcome}"><Output><ErrorInfo><Message>{SecurityElement.Escape(test.Message)}</Message></ErrorInfo></Output></UnitTestResult>""");
		var definitions = tests.Select((test, i) =>
			$"""<UnitTest id="{i}"><TestMethod className="{test.ClassName}" /></UnitTest>""");

		var path = Path.Combine(_directory, fileName);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, $"""
			<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
				<Results>{string.Concat(results)}</Results>
				<TestDefinitions>{string.Concat(definitions)}</TestDefinitions>
			</TestRun>
			""");
	}

	private record Test(string ClassName, string Name, string Outcome = "Failed", string? Message = null);
}
