using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Uno.HotReload.Diffing;
using Uno.HotReload.Tests.TestUtils;
using Uno.HotReload.Tracking;

namespace Uno.HotReload.Tests;

/// <summary>
/// The initial emit-check of <c>HotReloadManager.CreateAsync</c> (spec 047, D7): a project without
/// an output must be emitted, but an output already on disk is the module the running app loaded
/// and must be left untouched, or every delta targets a module the app does not have.
/// </summary>
[TestClass]
public sealed class Given_HotReloadManager_Bootstrap
{
	// The exact capability set reported by the .NET 10 CoreCLR (MetadataUpdater.GetCapabilities()).
	private static readonly string[] _capabilities =
		"Baseline AddMethodToExistingType AddStaticFieldToExistingType AddInstanceFieldToExistingType NewTypeDefinition ChangeCustomAttributes UpdateParameters GenericUpdateMethod GenericAddMethodToExistingType GenericAddFieldToExistingType"
			.Split(' ');

	public TestContext TestContext { get; set; } = null!;

	[TestMethod]
	[Description(
		"One project is built (its output is what the app loaded), another was never built. " +
		"Creating the manager must emit the missing output and leave the built one untouched.")]
	public async Task When_OneProjectIsNotBuilt_Then_TheBuiltOutputIsKept()
	{
		var ct = TestContext.CancellationTokenSource.Token;
		using var temp = new TempDirectory();
		using var fixture = TwoProjectSolution.Create(temp);
		var builtBytes = File.ReadAllBytes(fixture.AppDll);
		var builtWriteTime = File.GetLastWriteTimeUtc(fixture.AppDll);

		using var manager = await CreateManagerAsync(fixture, new HotReloadManagerHarness.RecordingHandler(), ct);

		File.Exists(fixture.OtherDll).Should().BeTrue("a project with no output still needs a baseline");
		File.GetLastWriteTimeUtc(fixture.AppDll).Should().Be(builtWriteTime, "the built output must not be written again");
		File.ReadAllBytes(fixture.AppDll).Should().Equal(
			builtBytes,
			"the built output is the module the running app loaded; rewriting it changes its MVID");
	}

	[TestMethod]
	[Description(
		"After an init that had to emit a missing project, an edit of the built project must " +
		"produce a delta for the module the app loaded (the built MVID), not for a re-emitted one.")]
	public async Task When_OneProjectIsNotBuilt_Then_DeltasTargetTheBuiltModule()
	{
		var ct = TestContext.CancellationTokenSource.Token;
		using var temp = new TempDirectory();
		using var fixture = TwoProjectSolution.Create(temp);
		var builtMvid = ReadMvid(fixture.AppDll);
		var handler = new HotReloadManagerHarness.RecordingHandler();

		using var manager = await CreateManagerAsync(fixture, handler, ct);
		await manager.ProcessFileChanges(Task.FromResult(ImmutableHashSet.Create(fixture.AppSourcePath)), ct);

		var (result, update) = handler.Calls.Should().ContainSingle().Subject;
		result.Should().Be(HotReloadOperationResult.Success);
		update.Deltas.Should().ContainSingle()
			.Which.ModuleId.Should().Be(builtMvid, "the client applies a delta only to the module it loaded");
	}

	[TestMethod]
	[Description(
		"An output that exists but cannot be read as an assembly (e.g. truncated by an interrupted " +
		"emit) is treated as missing and emitted again, while the readable built output is kept.")]
	public async Task When_AnOutputIsUnreadable_Then_ItIsEmittedAgain()
	{
		var ct = TestContext.CancellationTokenSource.Token;
		using var temp = new TempDirectory();
		using var fixture = TwoProjectSolution.Create(temp);
		File.WriteAllBytes(fixture.OtherDll, []);
		var builtBytes = File.ReadAllBytes(fixture.AppDll);

		using var manager = await CreateManagerAsync(fixture, new HotReloadManagerHarness.RecordingHandler(), ct);

		ReadMvid(fixture.OtherDll).Should().NotBeEmpty("the unreadable output is replaced by a real assembly");
		File.ReadAllBytes(fixture.AppDll).Should().Equal(builtBytes);
	}

	[TestMethod]
	[Description(
		"The init reports which projects it had to emit, by name, so a missing baseline is visible " +
		"in the dev-server output; the built project is not listed.")]
	public async Task When_OneProjectIsNotBuilt_Then_TheEmittedProjectIsReported()
	{
		var ct = TestContext.CancellationTokenSource.Token;
		using var temp = new TempDirectory();
		using var fixture = TwoProjectSolution.Create(temp);
		var reporter = new RecordingReporter();

		using var manager = await CreateManagerAsync(fixture, new HotReloadManagerHarness.RecordingHandler(), ct, reporter);

		var line = reporter.Outputs.Should().ContainSingle(o => Words(o).Contains("Other")).Subject;
		Words(line).Should().NotContain("App", "only the project without an output is emitted");
	}

	[TestMethod]
	[Description(
		"An output that exists but cannot be opened right now (e.g. a build is writing it) is kept " +
		"as the baseline: treating it as missing would rewrite a real build output.")]
	public async Task When_AnOutputCannotBeOpened_Then_ItIsKept()
	{
		var ct = TestContext.CancellationTokenSource.Token;
		using var temp = new TempDirectory();
		using var fixture = TwoProjectSolution.Create(temp);
		var builtBytes = File.ReadAllBytes(fixture.AppDll);

		using (BlockReading(fixture.AppDll))
		{
			using var manager = await CreateManagerAsync(fixture, new HotReloadManagerHarness.RecordingHandler(), ct);
		}

		File.ReadAllBytes(fixture.AppDll).Should().Equal(builtBytes, "an output that could not be opened is not rewritten");
	}

	[TestMethod]
	[Description(
		"A host that builds its own baseline asks for every project to be emitted; that switch keeps " +
		"rewriting outputs that already exist.")]
	public async Task When_EmitIsForced_Then_ExistingOutputsAreRewritten()
	{
		var ct = TestContext.CancellationTokenSource.Token;
		using var temp = new TempDirectory();
		using var fixture = TwoProjectSolution.Create(temp);
		var builtMvid = ReadMvid(fixture.AppDll);

		using var manager = await CreateManagerAsync(fixture, new HotReloadManagerHarness.RecordingHandler(), ct, forceEmit: true);

		ReadMvid(fixture.AppDll).Should().NotBe(builtMvid, "a forced emit rewrites every output");
	}

	private static ValueTask<HotReloadManager> CreateManagerAsync(
		TwoProjectSolution fixture,
		HotReloadManagerHarness.RecordingHandler handler,
		CancellationToken ct,
		RecordingReporter? reporter = null,
		bool forceEmit = false)
		=> HotReloadManager.CreateAsync(
			fixture.Solution,
			_capabilities,
			handler,
			new NoChangesDetector(),
			new DelegateSolutionUpdater(solution => new SolutionUpdateResult(
				solution.WithDocumentText(fixture.AppDocumentId, SourceText.From(AppSource("\"v2\""), Encoding.UTF8)),
				ChangeSet.IgnoreAll([]))),
			new HotReloadTracker((_, _) => ValueTask.CompletedTask, reporter: reporter),
			ct,
			forceEmit);

	// Windows: an exclusive handle (sharing violation). Elsewhere locks are advisory, so remove read access.
	private static IDisposable BlockReading(string path)
	{
		if (OperatingSystem.IsWindows())
		{
			return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
		}

		var mode = File.GetUnixFileMode(path);
		File.SetUnixFileMode(path, UnixFileMode.None);
		return new RestoreMode(path, mode);
	}

	private sealed class RestoreMode(string path, UnixFileMode mode) : IDisposable
	{
		public void Dispose()
		{
			if (!OperatingSystem.IsWindows())
			{
				File.SetUnixFileMode(path, mode);
			}
		}
	}

	private static string[] Words(string text)
		=> text.Split([' ', ',', '.', ':', '(', ')'], StringSplitOptions.RemoveEmptyEntries);

	private static string AppSource(string expression)
		=> $$"""
		public class C
		{
			public static string M() => {{expression}};
		}
		""";

	private static Guid ReadMvid(string path)
	{
		using var stream = File.OpenRead(path);
		using var pe = new PEReader(stream);
		var metadata = pe.GetMetadataReader();
		return metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
	}

	/// <summary>
	/// "App" built the way MSBuild builds it (its own compilation, portable PDB beside it) and
	/// "Other" with no output at all, as a never-built project of the solution. Compilation is
	/// non-deterministic, so a re-emit can never reproduce the built bytes or MVID by chance.
	/// </summary>
	private sealed class TwoProjectSolution : IDisposable
	{
		public required AdhocWorkspace Workspace { get; init; }
		public required Solution Solution { get; init; }
		public required DocumentId AppDocumentId { get; init; }
		public required string AppSourcePath { get; init; }
		public required string AppDll { get; init; }
		public required string OtherDll { get; init; }

		public static TwoProjectSolution Create(TempDirectory temp)
		{
			var appId = ProjectId.CreateNewId();
			var appDocumentId = DocumentId.CreateNewId(appId);
			var appPath = Path.Join(temp.Path, "App.cs");
			var appDll = Path.Join(temp.Path, "obj", "App.dll");
			var otherId = ProjectId.CreateNewId();
			var otherPath = Path.Join(temp.Path, "Other.cs");
			var otherDll = Path.Join(temp.Path, "obj", "Other.dll");
			var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: false);
			MetadataReference[] references = [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)];

			var workspace = new AdhocWorkspace();
			workspace.AddProject(ProjectInfo.Create(
					appId,
					VersionStamp.Create(),
					name: "App",
					assemblyName: "App",
					language: LanguageNames.CSharp,
					filePath: Path.Join(temp.Path, "App.csproj"),
					compilationOptions: options,
					documents: [Document(appDocumentId, "App.cs", appPath, AppSource("\"v1\""))],
					metadataReferences: references)
				.WithCompilationOutputInfo(default(CompilationOutputInfo).WithAssemblyPath(appDll)));
			workspace.AddProject(ProjectInfo.Create(
					otherId,
					VersionStamp.Create(),
					name: "Other",
					assemblyName: "Other",
					language: LanguageNames.CSharp,
					filePath: Path.Join(temp.Path, "Other.csproj"),
					compilationOptions: options,
					documents: [Document(DocumentId.CreateNewId(otherId), "Other.cs", otherPath, "public class O { }")],
					metadataReferences: references)
				.WithCompilationOutputInfo(default(CompilationOutputInfo).WithAssemblyPath(otherDll)));

			var solution = workspace.CurrentSolution;
			BuildLikeMSBuild(solution.GetProject(appId)!, appDll);

			return new TwoProjectSolution
			{
				Workspace = workspace,
				Solution = solution,
				AppDocumentId = appDocumentId,
				AppSourcePath = appPath,
				AppDll = appDll,
				OtherDll = otherDll,
			};
		}

		public void Dispose()
			=> Workspace.Dispose();

		private static DocumentInfo Document(DocumentId id, string name, string path, string text)
			=> DocumentInfo.Create(
				id,
				name: name,
				loader: TextLoader.From(TextAndVersion.Create(SourceText.From(text, Encoding.UTF8), VersionStamp.Create(), path)),
				filePath: path);

		private static void BuildLikeMSBuild(Project project, string dllPath)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(dllPath)!);
			var compilation = project.GetCompilationAsync().GetAwaiter().GetResult()!;
			using var dll = File.Create(dllPath);
			using var pdb = File.Create(Path.ChangeExtension(dllPath, ".pdb"));
			var result = compilation.Emit(dll, pdb);
			if (!result.Success)
			{
				throw new InvalidOperationException($"Failed to build {project.Name}: {string.Join(", ", result.Diagnostics)}");
			}
		}
	}
}
