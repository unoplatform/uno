#nullable enable

using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.UI.Xaml.Controls;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Data;

public sealed partial class XBind_InterfaceMembers : UserControl
{
	public XBind_InterfaceMembers(XBindInterfaceMembersViewModel vm)
	{
		VM = vm;
		this.InitializeComponent();
	}

	public XBindInterfaceMembersViewModel VM { get; }

	public string Describe(int count) => $"{count} items";
}

public interface IXBindNamed : INotifyPropertyChanged
{
	string Title { get; }

	double Level { get; set; }

	IXBindNamed? Child { get; }
}

/// <summary>
/// Implements its members explicitly: a lookup by name on this type finds none of them.
/// </summary>
public sealed class XBindExplicitlyNamed(string title, XBindExplicitlyNamed? child = null) : IXBindNamed
{
	private string _title = title;
	private double _level;
	private XBindExplicitlyNamed? _child = child;

	public event PropertyChangedEventHandler? PropertyChanged;

	string IXBindNamed.Title => _title;

	double IXBindNamed.Level
	{
		get => _level;
		set
		{
			_level = value;
			RaisePropertyChanged(nameof(IXBindNamed.Level));
		}
	}

	IXBindNamed? IXBindNamed.Child => _child;

	public void SetTitle(string title)
	{
		_title = title;
		RaisePropertyChanged(nameof(IXBindNamed.Title));
	}

	public void SetChild(XBindExplicitlyNamed? child)
	{
		_child = child;
		RaisePropertyChanged(nameof(IXBindNamed.Child));
	}

	private void RaisePropertyChanged(string name)
		=> PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class XBindInterfaceMembersViewModel(XBindExplicitlyNamed named) : INotifyPropertyChanged
{
	// An array has no public Count.
	private IReadOnlyList<string> _items = new[] { "first", "second" };

	public event PropertyChangedEventHandler? PropertyChanged;

	public IXBindNamed Named { get; } = named;

	public IReadOnlyList<string> Items
	{
		get => _items;
		set
		{
			_items = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Items)));
		}
	}
}
