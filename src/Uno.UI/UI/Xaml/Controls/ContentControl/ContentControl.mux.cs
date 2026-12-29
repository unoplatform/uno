using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;

namespace Microsoft.UI.Xaml.Controls;

public partial class ContentControl
{
	internal override string GetPlainText()
	{
		var content = Content;

		if (content is not null)
		{
			return FrameworkElement.GetStringFromObject(content);
		}

		return null;
	}

	// MUX Reference ContentControl.cpp, lines 572-596, tag winui3/release/2.5.1
	private ListViewBaseItemPresenter m_pListViewBaseItemChrome;

	// Sets the Grid/ListViewItem-specific chrome. If we add CSelectorItem, move this and the associated field
	// there. This method takes and releases refs as required. Passing in NULL clears the chrome.
	internal void SetGridViewItemChrome(ListViewBaseItemPresenter pChrome)
	{
		if (m_pListViewBaseItemChrome is not null)
		{
			m_pListViewBaseItemChrome.SetChromedListViewBaseItem(null);
			m_pListViewBaseItemChrome = null;
		}

		if (pChrome is not null)
		{
			m_pListViewBaseItemChrome = pChrome;
		}
	}

	// Gets the Grid/ListViewItem-specific chrome.
	internal ListViewBaseItemPresenter GetGridViewItemChromeNoRef() => m_pListViewBaseItemChrome;

	private bool m_bInOnApplyTemplate;

	// MUX Reference ContentControl.cpp (CContentControl::ApplyTemplate), tag winui3/release/2.5.1, commit ba3a8d59e
	private protected override void ApplyTemplate(out bool addedVisuals)
	{
		base.ApplyTemplate(out addedVisuals);

		if (m_bInOnApplyTemplate)
		{
			return;
		}

		m_bInOnApplyTemplate = true;
		try
		{
			if (GetFirstChild() is null && GetValue(ContentProperty) is { } content)
			{
				CreateDefaultVisuals(content);
				addedVisuals = GetFirstChild() is not null;
			}
		}
		finally
		{
			m_bInOnApplyTemplate = false;
		}
	}

	// MUX Reference ContentControl.cpp (CContentControl::CreateDefaultVisuals), tag winui3/release/2.5.1, commit ba3a8d59e
	private void CreateDefaultVisuals(object content)
	{
		// If the content is a UIElement then show it.
		if (content is UIElement ui)
		{
#if HAS_UNO
			// TODO Uno: No E_INVALIDARG for an element that already has a parent: AddChild moves it here.
			AddChild(ui);
#else
			//if (pUI->IsAssociated() && !pUI->DoesAllowMultipleAssociation())
			//{
			//	IFC_RETURN(E_INVALIDARG);
			//}

			//IFC_RETURN(pParent->AddChild(pUI));
#endif
		}
		else
		{
#if HAS_UNO
			// WinUI writes the m_pTemplate field, which a style can still replace. Below Local precedence,
			// a default style applied on load or a style set later replaces this template the same way.
			SetValue(TemplateProperty, CreateDefaultTemplate(), DependencyPropertyValuePrecedences.BuiltInStyle);
#else
			//ReleaseInterface(pParent->m_pTemplate);
			//IFC_RETURN(CreateDefaultTemplate(&pParent->m_pTemplate, pParent, strBindingPath));
#endif
			ApplyTemplate(out _);
		}
	}

	// MUX Reference ContentControl.cpp (CContentControl::CreateDefaultTemplate), tag winui3/release/2.5.1, commit ba3a8d59e
	private static ControlTemplate CreateDefaultTemplate()
	{
		// <ControlTemplate>
		//   <Grid Background="{TemplateBinding Background}">
		//     <TextBlock Text="{Binding}" HorizontalAlignment="Left" VerticalAlignment="Top" TextAlignment="Left" TextWrapping="NoWrap" />
		//   </Grid>
		// </ControlTemplate>
		return new ControlTemplate(null, static (_, settings) =>
		{
			var grid = new Grid();
			settings.OnMemberCreated(grid);
			grid.SetBinding(Panel.BackgroundProperty, new Binding { Path = new(nameof(Background)), RelativeSource = RelativeSource.TemplatedParent });

			var textBlock = new TextBlock
			{
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				TextAlignment = TextAlignment.Left,
				TextWrapping = TextWrapping.NoWrap,
			};
			settings.OnMemberCreated(textBlock);
			textBlock.SetBinding(TextBlock.TextProperty, new Binding());

			grid.Children.Add(textBlock);
			return grid;
		});
	}

	// MUX Reference ContentControl.cpp (CContentControl::SetValue, Control_Template), tag winui3/release/2.5.1, commit ba3a8d59e
	private protected override void OnTemplateChanged(DependencyPropertyChangedEventArgs e)
	{
		// If we're changing the template and the content is a UI element
		// then we need to ensure that the UI element is not associated with anything
		// Uno: not the Content getter, which returns the DataContext when Content isn't set.
		// Uno specific: Uno presenters take their content at once, not at measure, so before the first template (a control made
		// in code gets its default style on load) another presenter may already show it (TabView); leave it there.
		if (e.OldValue != e.NewValue &&
			GetValue(ContentProperty) is UIElement ui &&
			ui.GetParent() is UIElement parent &&
			(e.OldValue is not null || ReferenceEquals(parent, this)))
		{
			parent.RemoveChild(ui);
		}

		base.OnTemplateChanged(e);
	}

	// MUX Reference ContentControl.cpp (CContentControl::Content setter), tag winui3/release/2.5.1, commit ba3a8d59e
	private void InvalidateDefaultVisuals(object oldContent, object newContent)
	{
		// Default visuals are rebuilt only if either the old or the new content is a UIElement;
		// otherwise the TextBlock of the default visuals is reused.
		if ((oldContent is UIElement || newContent is UIElement) && Template is null)
		{
			if (GetFirstChild() is { } child)
			{
				RemoveChild(child);
			}

			InvalidateMeasure();
		}
	}
}
