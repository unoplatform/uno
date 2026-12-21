#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Uno;
using Uno.Extensions;
using Uno.UI.SourceGenerators.XamlGenerator.Utils;

namespace Uno.UI.SourceGenerators.XamlGenerator
{

	internal class XamlLazyApplyBlockIIndentedStringBuilder : IIndentedStringBuilder, IDisposable
	{
		private bool _applyOpened;
		private readonly IIndentedStringBuilder _source;
		private readonly NameScope _scope;
		private readonly IndentedStringBuilder _inner = new();
		private IDisposable? _applyDisposable;
		private readonly string? _xamlApplyPrefix;
		private readonly string? _delegateType;
		private readonly bool _exposeContext;
		private readonly string? _exposeContextMethod;
		private readonly string _appliedType;
		private readonly bool _passTemplateSettings;
		private readonly string? _localResourceOwner;
		private readonly string? _dispatchedSettings;
		private int _dispatchedIndex = -1;

		/// <summary>
		/// Name of the callback method generated in the scope that is being used for this apply, if any.
		/// </summary>
		public string? MethodName => _exposeContextMethod;

		/// <summary>
		/// The name of the element on which this apply method will be applied.
		/// </summary>
		public string AppliedParameterName => "__p1";

		/// <summary>
		/// Whether the block is a case of the dispatch method of a class declared for a template.
		/// </summary>
		public bool IsTemplateDispatched => _dispatchedSettings == "__settings";

		public string AppliedType => _appliedType;

		public string? LocalResourceOwner => _localResourceOwner;

		/// <summary>
		/// Member of a scope class that holds the delegate to its dispatch method.
		/// </summary>
		public const string DispatcherMember = "__xamlApply";

		/// <summary>
		/// Name of the dispatch method of a scope class.
		/// </summary>
		public const string DispatchMethod = "__XamlApply";

		/// <summary>
		/// 
		/// </summary>
		/// <param name="source"></param>
		/// <param name="scope">The scope into which this apply method is being generated.</param>
		/// <param name="declaringObject">The XAML object definition for which this apply method is being generated.</param>
		/// <param name="appliedType">Type of the <see cref="AppliedParameterName"/>.</param>
		/// <param name="xamlApplyPrefix">Enable strongly typed XamlApply with the given method prefix.</param>
		/// <param name="delegateType"></param>
		/// <param name="exposeContext">Indicates if the scope should be provided as '__that' parameter in the callback method.</param>
		/// <param name="passTemplateSettings">Indicates if the materializing template's settings should be provided as '__settings' parameter in the callback method.</param>
		/// <param name="localResourceOwner">Name of the resource owner to forward to the callback method, when it is not reachable from there.</param>
		public XamlLazyApplyBlockIIndentedStringBuilder(
			IIndentedStringBuilder source,
			NameScope scope,
			XamlObjectDefinition declaringObject,
			INamedTypeSymbol? appliedType, // Note: Applied type might be different that the declaringObject.Type when declared object is wrapped into a another type, like for the ElementSub (deferred loading).
			string? xamlApplyPrefix,
			string? delegateType,
			bool exposeContext,
			bool passTemplateSettings = false,
			string? localResourceOwner = null,
			string? dispatchedSettings = null)
		{
			_dispatchedSettings = dispatchedSettings;
			_source = source;
			_scope = scope;
			_xamlApplyPrefix = xamlApplyPrefix;
			_delegateType = delegateType;
			_exposeContext = exposeContext;
			_passTemplateSettings = passTemplateSettings;
			_localResourceOwner = localResourceOwner;
			_appliedType = appliedType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? "global::System.Object";

			_exposeContextMethod = _xamlApplyPrefix is null && exposeContext && dispatchedSettings is null
				? _scope.RegisterMethod(
					$"ApplyTo_{declaringObject.Key.TrimStart(scope.ClassName).TrimStart('_')}", // Note: We trim the scope.ClassName sor for Template methods path will be relative to the scope class itself inst of the full path.
					(_, sb) => sb.AppendMultiLineIndented(_inner.ToString()))
				: null; // DUmped inline (delegate)
		}

		private void TryWriteApply()
		{
			if (!_applyOpened)
			{
				_applyOpened = true;

				IDisposable? blockDisposable;

				var delegateString = !_delegateType.IsNullOrEmpty() ? "(" + _delegateType + ")" : "";

				if (_dispatchedSettings is not null)
				{
					// The body becomes one case of the scope's dispatch method, so no delegate or closure is needed for it.
					_dispatchedIndex = _scope.ApplyCases.Count;
					_scope.ApplyCases.Add(null);

					_source.AppendIndented($".{_xamlApplyPrefix}_XamlApply(__that.{DispatcherMember}, {_dispatchedIndex}, __nameScope, {_dispatchedSettings}, {_localResourceOwner ?? "null"})");
					blockDisposable = null;
				}
				else if (_xamlApplyPrefix is not null)
				{
					_inner.Indent(_source.CurrentLevel);
					blockDisposable = _source.BlockInvariant($".{_xamlApplyPrefix}_XamlApply({delegateString}({AppliedParameterName} => ");
				}
				else if (_exposeContext)
				{
					// This syntax is used to avoid closing on __that and __namescope when running in HotReload.
					// __settings is passed the same way rather than captured, since this shape is a class-level
					// method and the enclosing template's local is out of reach.
					var settingsArg = _passTemplateSettings ? "__settings, " : "";
					// Unannotated: generated files have no #nullable context, so a '?' here raises CS8669.
					var settingsParameter = _passTemplateSettings
						? ", global::Uno.UI.TemplateMaterializationSettings __settings"
						: "";

					// A resource owner that only exists as a lambda or method parameter cannot be seen from this
					// class-level method, so it travels with the call instead.
					var ownerArg = _localResourceOwner is null ? "" : $"{_localResourceOwner}, ";
					var ownerParameter = _localResourceOwner is null ? "" : $", object {_localResourceOwner}";

					_source.AppendIndented($".GenericApply(__that, __nameScope, {settingsArg}{ownerArg}{_exposeContextMethod}");

					AnalyzerSuppressionsGenerator.GenerateTrimExclusions(_inner);
					blockDisposable = _inner.BlockInvariant($"private void {_exposeContextMethod}({_appliedType} {AppliedParameterName}, {_scope.ClassName} __that, global::Microsoft.UI.Xaml.NameScope __nameScope{settingsParameter}{ownerParameter})");
				}
				else
				{
					_inner.Indent(_source.CurrentLevel);
					blockDisposable = _source.BlockInvariant($".GenericApply({delegateString}(({AppliedParameterName}) => ");
				}

				_applyDisposable = new DisposableAction(() =>
				{
					if (_dispatchedIndex >= 0)
					{
						_source.AppendLine();
						_scope.ApplyCases[_dispatchedIndex] = new ApplyCase(_appliedType, _inner.ToString(), _localResourceOwner);
					}
					else if (_xamlApplyPrefix != null || !_exposeContext)
					{
						// lambda block
						_source.Append(_inner.ToString());
						blockDisposable!.Dispose();
						_source.AppendLineIndented("))");
					}
					else if (_exposeContext)
					{
						// named method
						_source.Append(")");
						_source.AppendLine();

						blockDisposable!.Dispose();
					}
					else
					{
						_source.AppendLineIndented("))");
					}
				});
			}
		}
		public int CurrentLevel => _inner.CurrentLevel;

		public void Append(string text)
		{
			TryWriteApply();
			_inner.Append(text);
		}

		public void AppendLine()
		{
			TryWriteApply();
			_inner.AppendLine();
		}

		public void AppendMultiLineIndented(string text)
		{
			TryWriteApply();
			_inner.AppendMultiLineIndented(text);
		}

		public IDisposable Block(IFormatProvider formatProvider, string pattern, params object[] parameters)
		{
			TryWriteApply();
			return _inner.Block(formatProvider, pattern, parameters);
		}

		public IDisposable Block(int count = 1)
		{
			TryWriteApply();
			return _inner.Block(count);
		}

		public IDisposable Indent(int count = 1)
		{
			TryWriteApply();
			return _inner.Indent(count);
		}

		public void AppendIndented(string text)
		{
			TryWriteApply();
			_inner.AppendIndented(text);
		}

		public void AppendIndented(ReadOnlySpan<char> text)
		{
			TryWriteApply();
			_inner.AppendIndented(text);
		}

		public void AppendFormatIndented(IFormatProvider formatProvider, string text, params object[] replacements)
		{
			TryWriteApply();
			_inner.AppendFormatIndented(formatProvider, text, replacements);
		}

		public void Dispose()
		{
			_applyDisposable?.Dispose();
		}

		public override string ToString() => _inner.ToString();
	}

}
