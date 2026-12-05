#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.Diagnostics;

// On WebAssembly AOT, Mono writes an exception filter's result over the first argument of a static method
// (dotnet/runtime#136780, fixed after 11.0.0, not in 10.0). Remove this guard once every runtime Uno supports has the fix.
// It flags a static method that reads its first argument where code can run after one of its filters: after the filtered
// try, in a finally or fault block inside it (run by the second pass), or anywhere a loop leads back to from there.
// Instance methods are safe: Mono doesn't write `this` back. It reads the IL of the assemblies below, not their
// WebAssembly-only variants.
[UITestClass]
public class Given_StaticExceptionFilters
{
	private static readonly Dictionary<short, OpCode> _opCodes = typeof(OpCodes)
		.GetFields(BindingFlags.Public | BindingFlags.Static)
		.Select(f => (OpCode)f.GetValue(null)!)
		.ToDictionary(o => o.Value);

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26822")]
	public void When_Static_Method_Has_Filter_First_Argument_Is_Not_Read_After_It()
	{
		var offenders = new List<string>();
		var assemblies = new[]
		{
			typeof(global::Microsoft.UI.Text.RichEditTextDocument).Assembly,
			typeof(global::Microsoft.UI.Composition.Compositor).Assembly,
			typeof(global::Microsoft.UI.Dispatching.DispatcherQueue).Assembly,
			typeof(global::Windows.Storage.Streams.IRandomAccessStream).Assembly,
			typeof(global::Windows.Foundation.Point).Assembly,
		};
		foreach (var assembly in assemblies.Distinct())
		{
			foreach (var type in GetTypes(assembly))
			{
				foreach (var method in type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
				{
					if (ReadsFirstArgumentAfterFilter(method))
					{
						offenders.Add($"{type.FullName}.{method.Name}");
					}
				}
			}
		}

		Assert.AreEqual(
			0,
			offenders.Count,
			"On WebAssembly AOT, a static method that reads its first parameter after a `catch ... when` filter gets a "
			+ "corrupted argument (https://github.com/dotnet/runtime/issues/136780, not fixed in .NET 10 and 11.0.0). "
			+ "Catch without a filter and rethrow from the catch (`catch (X e) { if (!condition) { throw; } ... }`), "
			+ "or make the method an instance method:" + Environment.NewLine
			+ string.Join(Environment.NewLine, offenders));
	}

	[TestMethod]
	public void When_Shapes_Are_Scanned_Only_Unsafe_Ones_Are_Flagged()
	{
		Assert.IsTrue(Scan(nameof(Shapes.ReadInCatch)));
		Assert.IsTrue(Scan(nameof(Shapes.ReadInFinallyInsideTry)));
		Assert.IsTrue(Scan(nameof(Shapes.ReadInLoop)));
		Assert.IsFalse(Scan(nameof(Shapes.ReadOnlyBeforeFilter)));
		Assert.IsFalse(Scan(nameof(Shapes.NoFilter)));
		Assert.IsFalse(Scan(nameof(Shapes.ReadSecondOnly)));
		Assert.IsFalse(ReadsFirstArgumentAfterFilter(typeof(Shapes).GetMethod(nameof(Shapes.Instance))!));

		static bool Scan(string name)
			=> ReadsFirstArgumentAfterFilter(typeof(Shapes).GetMethod(name, BindingFlags.Static | BindingFlags.Public)!);
	}

	private static IEnumerable<Type> GetTypes(Assembly assembly)
	{
		try
		{
			return assembly.GetTypes();
		}
		catch (ReflectionTypeLoadException e)
		{
			return e.Types.OfType<Type>();
		}
	}

	private static bool ReadsFirstArgumentAfterFilter(MethodInfo method)
	{
		if (!method.IsStatic || method.GetParameters().Length == 0 || method.GetMethodBody() is not { } body)
		{
			return false;
		}

		var clauses = body.ExceptionHandlingClauses;
		var filters = clauses.Where(c => c.Flags == ExceptionHandlingClauseOptions.Filter).ToList();
		if (filters.Count == 0)
		{
			return false;
		}

		var (reads, branches) = Decode(body.GetILAsByteArray()!);
		foreach (var filter in filters)
		{
			var tryEnd = filter.TryOffset + filter.TryLength;

			// A loop that leads back from the code after the filter reruns earlier code with the corrupted argument.
			var dangerStart = tryEnd;
			bool lowered;
			do
			{
				lowered = false;
				foreach (var (source, target) in branches)
				{
					if (source >= dangerStart && target < dangerStart)
					{
						dangerStart = target;
						lowered = true;
					}
				}
			}
			while (lowered);

			var secondPassBlocks = clauses
				.Where(c => (c.Flags == ExceptionHandlingClauseOptions.Finally || c.Flags == ExceptionHandlingClauseOptions.Fault)
					&& c.TryOffset >= filter.TryOffset
					&& c.TryOffset < tryEnd)
				.ToList();

			foreach (var read in reads)
			{
				var inOwnFilter = dangerStart == tryEnd && read >= filter.FilterOffset && read < filter.HandlerOffset;
				var afterFilter = read >= dangerStart && !inOwnFilter;
				var inSecondPass = secondPassBlocks.Any(c => read >= c.HandlerOffset && read < c.HandlerOffset + c.HandlerLength);
				if (afterFilter || inSecondPass)
				{
					return true;
				}
			}
		}

		return false;
	}

	private static (List<int> FirstArgumentReads, List<(int Source, int Target)> Branches) Decode(byte[] il)
	{
		var reads = new List<int>();
		var branches = new List<(int, int)>();
		var offset = 0;
		while (offset < il.Length)
		{
			var start = offset;
			var value = (short)il[offset++];
			if (value == 0xFE)
			{
				value = (short)(0xFE00 | il[offset++]);
			}

			var opCode = _opCodes[value];
			var operandSize = GetOperandSize(opCode.OperandType, il, offset);
			var next = offset + operandSize;

			if (opCode == OpCodes.Ldarg_0
				|| ((opCode == OpCodes.Ldarg_S || opCode == OpCodes.Ldarga_S || opCode == OpCodes.Starg_S) && il[offset] == 0)
				|| ((opCode == OpCodes.Ldarg || opCode == OpCodes.Ldarga || opCode == OpCodes.Starg) && BitConverter.ToUInt16(il, offset) == 0))
			{
				reads.Add(start);
			}

			switch (opCode.OperandType)
			{
				case OperandType.ShortInlineBrTarget:
					branches.Add((start, next + (sbyte)il[offset]));
					break;
				case OperandType.InlineBrTarget:
					branches.Add((start, next + BitConverter.ToInt32(il, offset)));
					break;
				case OperandType.InlineSwitch:
					var count = BitConverter.ToInt32(il, offset);
					for (var i = 0; i < count; i++)
					{
						branches.Add((start, next + BitConverter.ToInt32(il, offset + 4 + 4 * i)));
					}
					break;
			}

			offset = next;
		}

		return (reads, branches);
	}

	private static int GetOperandSize(OperandType type, byte[] il, int offset) => type switch
	{
		OperandType.InlineNone => 0,
		OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
		OperandType.InlineVar => 2,
		OperandType.InlineI8 or OperandType.InlineR => 8,
		OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, offset),
		_ => 4,
	};

	private sealed class Shapes
	{
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static void Use(object value) => GC.KeepAlive(value);

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static bool Yes() => true;

		public static void ReadInCatch(Stream stream)
		{
			try
			{
				Use(1);
			}
			catch (Exception) when (Yes())
			{
				Use(stream);
			}
		}

		public static void ReadInFinallyInsideTry(Stream stream)
		{
			try
			{
				try
				{
					Use(1);
				}
				finally
				{
					Use(stream);
				}
			}
			catch (Exception) when (Yes())
			{
			}
		}

		public static void ReadInLoop(Stream stream)
		{
			for (var i = 0; i < 2; i++)
			{
				try
				{
					Use(stream);
				}
				catch (Exception) when (Yes())
				{
				}
			}
		}

		public static Exception? ReadOnlyBeforeFilter(Stream stream)
		{
			try
			{
				Use(stream);
				return null;
			}
			catch (Exception error) when (Yes())
			{
				return error;
			}
		}

		public static void NoFilter(Stream stream)
		{
			try
			{
				Use(1);
			}
			catch (Exception)
			{
				Use(stream);
			}
		}

		public static void ReadSecondOnly(Stream first, Stream second)
		{
			try
			{
				Use(first);
			}
			catch (Exception) when (Yes())
			{
				Use(second);
			}
		}

		public void Instance(Stream stream)
		{
			try
			{
				Use(1);
			}
			catch (Exception) when (Yes())
			{
				Use(stream);
			}
		}
	}
}
