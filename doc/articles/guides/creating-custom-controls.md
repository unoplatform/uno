---
uid: Uno.Tutorials.CreatingCustomControls  
---  

# Creating Custom Controls

Custom controls in the Uno Platform enable developers to create reusable UI components that work seamlessly across iOS, Android, WebAssembly, Linux, macOS, and Windows. Uno Platform supports the same approach as WinUI/WinAppSDK, with a few specific considerations for cross-platform compatibility.

> [!NOTE]  
> For a more detailed explanation of creating custom controls, including dependency properties and control templates, refer to the official WinUI documentation: [Build XAML controls with C# | Microsoft Learn](https://learn.microsoft.com/windows/apps/winui/winui3/xaml-templated-controls-csharp-winui-3).

If you're not familiar with concepts such as **dependency properties**, **control templates**, and **visual states**, it might be useful to explore those topics before diving into custom controls. These are fundamental concepts for creating reusable, maintainable UI components:

- **Dependency Properties**: These are properties that are tracked by a dedicated property system to allow binding, styling, animations, and tracking value changes to work. For more information, see [Dependency properties overview | Microsoft Learn](https://learn.microsoft.com/windows/uwp/xaml-platform/dependency-properties-overview).
- **Control Templates**: These define the visual structure and behavior of a control, allowing you to separate design from logic. Check out [Control templates | Microsoft Learn](https://learn.microsoft.com/windows/apps/design/style/xaml-control-templates) for further reading.
- **Visual States and Visual State Manager**: Visual states help you define different appearances for a control depending on its state (e.g., pressed, focused). Learn more here: [VisualStateManager Class | Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/api/system.windows.visualstatemanager).

## Default Styles in `Themes/Generic.xaml`

As in WinUI, a templated control gets its default style from `Themes/Generic.xaml`, without any reference to that file in `App.xaml`. Set `DefaultStyleKey` in the control's constructor:

```csharp
public partial class MyControl : Control
{
    public MyControl()
    {
        DefaultStyleKey = typeof(MyControl);
    }
}
```

Then add a `Style` without an `x:Key` whose `TargetType` is the control to `Themes/Generic.xaml`, in the project that defines the control:

```xml
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:local="using:MyApp">

    <Style TargetType="local:MyControl">
        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="local:MyControl">
                    <Border Background="{TemplateBinding Background}" />
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

</ResourceDictionary>
```

The style is looked up in the same places as in WinUI:

1. The `Themes/Generic.xaml` of the library that defines the control, including the dictionaries it merges through `MergedDictionaries`.
1. The app's own `Themes/Generic.xaml`, but only when the control's library has no `Themes/Generic.xaml` of its own. Controls defined in the app project itself use this file.

Merging `Themes/Generic.xaml` into `App.xaml` is not needed. It still works, but its styles then also apply as implicit styles of the app, on top of the default styles.

To share controls between apps, put them in a control library, see [How to Create Control Libraries](xref:Guide.HowTo.Create-Control-Library).

## Handling Platform-Specific Adjustments

In some cases, custom control behavior might need adjustments based on the platform. Uno Platform provides the flexibility to handle platform-specific differences using conditional code in both XAML and C#. For XAML, platform-specific XML namespaces can be utilized, while `#if` preprocessor directives are available in C#. For more details, refer to the documentation on [Platform-Specific C#](xref:Uno.Development.PlatformSpecificCSharp) and [XAML Conditions](xref:Uno.Development.PlatformSpecificXaml).
