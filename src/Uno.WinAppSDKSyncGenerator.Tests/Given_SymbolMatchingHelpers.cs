using System.Linq;
using AwesomeAssertions;
using Basic.Reference.Assemblies;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.WinAppSDKSyncGenerator.Helpers;

namespace Uno.WinAppSDKSyncGenerator.Tests;

[TestClass]
public class Given_SymbolMatchingHelpers
{
	private const string WinUISource = """
		using System.Collections;
		using System.Collections.Generic;

		namespace Microsoft.UI.Xaml
		{
			public class SetterBase { }
			public class Brush { }

			public sealed class SetterBaseCollection
			{
				public void Add(SetterBase item) { }
				public SetterBase this[int index] { get => null; set { } }
				public SetterBase GetFirst() => null;
				public void Paint(Brush brush) { }
				public void PaintAll(IList<Brush> brushes) { }
			}

			public class Transition { }

			public sealed class TransitionCollection
			{
				public IEnumerator<Transition> GetEnumerator() => null;
				public IEnumerator<Brush> GetRange(int index, int count) => null;
				public IEnumerable Reverse() => null;
			}
		}
		""";

	// Uno makes SetterBase abstract and inherits the collection members from a generic base.
	private const string UnoSource = """
		using System.Collections.Generic;

		namespace Microsoft.UI.Xaml
		{
			public abstract class SetterBase { }
			public class OtherBrush { }

			public class DependencyObjectCollection<T>
			{
				public void Add(T item) { }
				public T this[int index] { get => default; set { } }
				public T GetFirst() => default;
				public void Paint(OtherBrush brush) { }
				public void PaintAll(IList<OtherBrush> brushes) { }
			}

			public sealed class SetterBaseCollection : DependencyObjectCollection<SetterBase> { }

			public class Transition { }

			public class TransitionCollection : List<Transition>
			{
				public new Enumerator GetRange(int index, int count) => default;
				public new void Reverse() { }
			}
		}
		""";

	[TestMethod]
	public void When_Inherited_Method_Parameter_Type_Is_Abstract_In_Uno()
		=> AreMatching("Add").Should().BeTrue();

	[TestMethod]
	public void When_Inherited_Method_Return_Type_Is_Abstract_In_Uno()
		=> AreMatching("GetFirst").Should().BeTrue();

	[TestMethod]
	public void When_Inherited_Indexer_Type_Is_Abstract_In_Uno()
		=> AreMatching("this[]").Should().BeTrue();

	[TestMethod]
	public void When_Parameter_Type_Differs()
		=> AreMatching("Paint").Should().BeFalse();

	[TestMethod]
	public void When_Parameter_Type_Argument_Differs()
		=> AreMatching("PaintAll").Should().BeFalse();

	// List<T>.GetEnumerator returns the List<T>.Enumerator struct, not IEnumerator<T>.
	[TestMethod]
	public void When_Inherited_Return_Type_Implements_Interface()
		=> AreMatching("GetEnumerator", "TransitionCollection", inherited: true).Should().BeTrue();

	[TestMethod]
	public void When_Return_Type_Implements_Interface_Of_Other_Type_Argument()
		=> AreMatching("GetRange", "TransitionCollection", inherited: false).Should().BeFalse();

	[TestMethod]
	public void When_Return_Type_Does_Not_Implement_Interface()
		=> AreMatching("Reverse", "TransitionCollection", inherited: false).Should().BeFalse();

	private static bool AreMatching(string memberName, string typeName = "SetterBaseCollection", bool inherited = true)
	{
		var winUIMember = GetCollectionType(WinUISource, typeName).GetMembers(memberName).Single();
		var unoType = GetCollectionType(UnoSource, typeName);
		var unoMember = (inherited ? unoType.BaseType! : unoType).GetMembers(memberName).Single();

		return SymbolMatchingHelpers.AreMatching(winUIMember, unoMember);
	}

	private static INamedTypeSymbol GetCollectionType(string source, string typeName)
	{
		var compilation = CSharpCompilation.Create(
			"Test",
			[CSharpSyntaxTree.ParseText(source)],
			Net100.References.All,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		return compilation.GetTypeByMetadataName($"Microsoft.UI.Xaml.{typeName}")!;
	}
}
