#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Windows.Devices.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Testing;
using Uno.UI.RuntimeTests;

namespace Uno.UI.Samples.Tests;

internal record UnitTestMethodInfo
{
	private const StringComparison StrComp = StringComparison.InvariantCultureIgnoreCase;
	private readonly List<object?[]> _casesParameters;
	private readonly IList<PointerDeviceType> _injectedPointerTypes;

	public UnitTestMethodInfo(object testClassInstance, MethodInfo method)
		: this(testClassInstance.GetType(), method)
	{
	}

	public UnitTestMethodInfo(Type testClassType, MethodInfo method)
	{
		TestClassType = testClassType;
		Method = method;
		RunsOnUIThread = typeof(SamplesApp.UITests.SampleControlUITestBase).IsAssignableFrom(testClassType) ||
			HasCustomAttribute<RunsOnUIThreadAttribute>(method) ||
			HasCustomAttribute<RunsOnUIThreadAttribute>(method.DeclaringType);
		RequiresFullWindow =
			HasCustomAttribute<RequiresFullWindowAttribute>(method) ||
			HasCustomAttribute<RequiresFullWindowAttribute>(method.DeclaringType);

		var requiresScalingAttribute = method.GetCustomAttribute<RequiresScalingAttribute>() ?? method.DeclaringType?.GetCustomAttribute<RequiresScalingAttribute>();
		if (requiresScalingAttribute is not null)
		{
			RequiresScaling = requiresScalingAttribute.Scaling;
		}

		PassFiltersAsFirstParameter =
			HasCustomAttribute<FiltersAttribute>(method) ||
			HasCustomAttribute<FiltersAttribute>(method.DeclaringType);

		_casesParameters = method
			.GetCustomAttributes<Attribute>()
			.OfType<ITestDataSource>()
			.SelectMany(d => d.GetData(method))
			.ToList();

		if (_casesParameters is { Count: 0 })
		{
			_casesParameters.Add(Array.Empty<object>());
		}

		_injectedPointerTypes = method
			.GetCustomAttributes<InjectedPointerAttribute>()
			.Select(attr => attr.Type)
			.Distinct()
			.ToList();
	}

	public string Name => Method.Name;

	public MethodInfo Method { get; }

	public Type TestClassType { get; }

	public bool IsInScope(UnitTestEngineConfig config)
		=> !config.IsPlatformScope || PlatformTestScope.RunsOnPlatformTargets(TestClassType, Method);

	public bool RequiresFullWindow { get; }

	public float? RequiresScaling { get; }

	public bool RunsOnUIThread { get; }

	public bool PassFiltersAsFirstParameter { get; }

	public bool MatchesFilter(string[]? filters)
	{
		if (!(filters?.Any() ?? false))
		{
			return true;
		}

		var fullName = GetFullName();
		return filters.Any(filter =>
			Name.Contains(filter, StrComp)
			|| fullName.Contains(filter, StrComp));
	}

	private bool HasCustomAttribute<T>(MemberInfo? testMethod)
		=> testMethod?.GetCustomAttribute(typeof(T)) != null;

	// Adopted from https://github.com/microsoft/testfx/blob/47dee826a0a3eb7a2d9d089ed8aba9d2dabfe82e/src/Adapter/MSTest.TestAdapter/Helpers/AttributeHelpers.cs
	private static bool IsIgnored(ICustomAttributeProvider member, out string? ignoreMessage)
	{
		var attributes = member.GetCustomAttributes(typeof(ConditionBaseAttribute), inherit: false).Cast<ConditionBaseAttribute>();
		IEnumerable<IGrouping<string, ConditionBaseAttribute>> groups = attributes.GroupBy(attr => attr.GroupName);
		foreach (IGrouping<string, ConditionBaseAttribute>? group in groups)
		{
			bool atLeastOneInGroupIsSatisfied = false;
			string? firstNonSatisfiedMatch = null;
			foreach (ConditionBaseAttribute attribute in group)
			{
				bool shouldRun = attribute.Mode == ConditionMode.Include ? attribute.IsConditionMet : !attribute.IsConditionMet;
				if (shouldRun)
				{
					atLeastOneInGroupIsSatisfied = true;
					break;
				}

				firstNonSatisfiedMatch ??= attribute.IgnoreMessage;
			}

			if (!atLeastOneInGroupIsSatisfied)
			{
				ignoreMessage = firstNonSatisfiedMatch;
				return true;
			}
		}

		ignoreMessage = null;
		return false;
	}

	public bool IsIgnored(out string? ignoreMessage)
	{
		if (IsIgnored(Method, out ignoreMessage))
		{
			return true;
		}

		// Every class from the one being run up to the one declaring the method: a derived class narrows, a base class still applies.
		for (var type = TestClassType; type is not null; type = type.BaseType)
		{
			if (IsIgnored(type, out ignoreMessage))
			{
				return true;
			}

			if (type == Method.DeclaringType)
			{
				break;
			}
		}

		ignoreMessage = null;
		return false;
	}

	public IEnumerable<TestCase> GetCases()
	{
		var cases = _casesParameters.Select(parameters => new TestCase { Parameters = parameters });

		if (_injectedPointerTypes.Any())
		{
			var currentCases = cases.ToList();
			cases = _injectedPointerTypes.SelectMany(pointer => currentCases.Select(testCase => testCase with { Pointer = pointer }));
		}

		return cases;
	}

	public IEnumerable<TestCase> GetMatchingCases(string[]? filters)
	{
		var cases = GetCases().ToArray();
		if (!(filters?.Any() ?? false) || MatchesFilter(filters))
		{
			return cases;
		}

		return cases.Where(testCase => MatchesCaseFilter(testCase, filters));
	}

	private bool MatchesCaseFilter(TestCase testCase, string[] filters)
	{
		var caseName = testCase.ToString();
		var fullCaseName = GetFullName() + caseName;

		return filters.Any(filter =>
			caseName.Contains(filter, StrComp)
			|| fullCaseName.Contains(filter, StrComp));
	}

	private string GetFullName()
		=> TestClassType.FullName is { } testClassName
			? $"{testClassName}.{Name}"
			: Name;
}
