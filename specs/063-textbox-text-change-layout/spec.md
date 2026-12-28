# TextBox: a Text change doesn't force a layout pass

**Status**: Implemented
**Audience**: Internal engineering (Uno Platform maintainers)
**Issue**: [#27692](https://github.com/unoplatform/uno/issues/27692)

## 1. The defect

`TextBoxView.UpdateDisplayBlockText` ended with `Host.UpdateLayout()`, so every change of `TextBox.Text` laid out the
whole visual tree before the property-changed callback returned. A property can be set at a point where the tree must
not be laid out:

1. The items of an `ItemsRepeater` are removed one after the other. The first removal leaves the repeater waiting for a
   measure.
2. While the repeater processes the next removal, it clears the `DataContext` of the recycled element.
3. The bound `Text` of a `TextBox` in that element becomes `""`.
4. The `TextBox` runs a layout pass from the root, which measures the same repeater.
5. The repeater refuses, as in WinUI: *Cannot run layout in the middle of a collection change*.

The exception left the `Text` callback halfway. `Text` was already `""`, but the placeholder, the platform's input field,
the delete button and `TextChanged` were never updated. A recycled row bound to an empty string then showed no
placeholder, because its `Text` didn't change again. The binding engine logged the exception as an error.

WinUI also runs a layout pass here. When the size of the text changes, its text engine asks for a resize, and
`CTextBoxView::InvalidateView` calls `UpdateLayout`. The caller, `CTextBoxBase::TxNotify`, doesn't return a failure of that call,
so it can't interrupt the `Text` change. Uno's pass let it through.

This spec removes the pass instead of ignoring its failure (see section 5). **It is a difference from WinUI:** there, a size
read right after `Text` is set is already up to date.

## 2. Requirements

```gherkin
Scenario: An item with a bound TextBox leaves an ItemsRepeater
  Given an ItemsRepeater whose rows are TextBoxes with a bound Text
  When a row is removed from the source collection
  Then no binding error is logged
  And the TextBox of that row raises TextChanged

Scenario: A recycled row shows an empty value
  Given a row that showed some text and was removed
  When its TextBox is reused for an item with an empty string
  Then the placeholder is visible

Scenario: Code sets Text and moves the caret during a collection change
  Given a control that sets Text and then calls Select, as NumberBox does
  When it does so while its ItemsRepeater processes a collection change
  Then no exception is thrown
  And the selection is the one that was requested

Scenario: Code sets Text
  Given a loaded TextBox
  When code sets Text, with or without a call to Select afterwards
  Then no layout pass runs before the setter returns
  And the caret is scrolled into view once the next layout pass has run

Scenario: Code needs the new size at once
  Given a loaded TextBox
  When code sets Text and then reads a size, such as ActualHeight
  Then the size is the one from the last layout pass
  And it is up to date if the code calls UpdateLayout first
  And it is up to date in a TextChanged handler

Scenario: The TextBox is collapsed or was removed
  Given a TextBox that a layout pass doesn't reach
  When code sets Text and calls Select
  Then the application goes idle
  And the caret is scrolled into view once the TextBox is shown

Scenario: A row is recycled while the user composes text in it
  Given a composition in a TextBox of an ItemsRepeater row
  When the row is removed, which moves the focus
  Then the composed text is committed without an exception

Scenario: Code sets Text while the user composes text
  Given a composition in a TextBox
  When code sets Text, as the removal of a row with a bound Text does
  Then the composition ends
  And the TextBox shows the text set by code only

Scenario: The caret column after a text change
  Given a TextBox with centered lines
  When its text changes and the user presses Down
  Then the caret moves to the same column of the next line

Scenario: A revealed password is obscured
  Given a PasswordBox that shows its password
  When the password is obscured
  Then the next frame shows the masked text

Scenario: The user types
  Given a focused TextBox
  When the user types past the visible width
  Then the caret stays visible, as before
```

The absence of the logged error is a manual check, with the `TextBox_In_ItemsRepeater` sample. The tests assert what the
exception used to skip. For an obscured password, they assert that the recorded drawing is dropped and that the next one uses
the masked text. The typing scenario is covered by the existing `Given_TextBox` tests.

## 3. How it works

### Laying out after a text change

A `Text` change only invalidates the measure. The next layout pass picks it up.

An edit by the user still lays out synchronously, because the same input event goes on to move the caret and scroll to
it. The pass runs in `TextBoxCore.LayoutAfterUserEdit`, called once `Text` is assigned and its callbacks are done, not
from within them. `ProcessTextInput`, Cut and the delete button call it. An edit can therefore remove its own row: the
collection change is over when the layout runs.

An edit can itself start where a pass can't run, and then skips it:

- When a repeater removes the focused row, the loss of focus ends the composition, which commits its text on Win32.
- A handler can edit the text during a `Text` change.

A `Text` change by code also ends the composition. What the platform commits while the session restarts is ignored: it belongs
to the text that was just replaced. A commit that a platform sends later is a new input, and is inserted.

### Text geometry between the change and the layout

`TextBlock.ParsedText` is the layout of the text that carets, selections and hit tests read. When the text of a
`TextBox`'s display block changes, the block marks it stale. The next read parses the new text the way the next
layout will: at the finite width it was measured with, or else at the width of the viewport, then wider if the text needs
it, and with no height limit. It doesn't measure or arrange any element, so it is safe at any point. A measure pass clears
the mark.

Such a read parses the whole text one more time, which doubles the cost of an edit. `TextBox` itself therefore doesn't read
it on a change: the column that Up and Down keep is only marked stale, and measured after the layout, or on the next read.

The position of the input method window and of the Win32 caret comes from the same geometry. Win32, macOS, X11 and iOS skip
it while the layout is pending (`IsTextLayoutPending`), because it is sent again after the layout. Wayland and Android send
it together with the text, so they still parse twice.

Drawing is such a read too, so a frame painted before the layout shows the current text. That is why the refresh doesn't
invalidate the drawing itself: it can run while the block paints. The measure that is pending does it.

A `PasswordBox` also invalidates the drawing, so a frame rendered before the layout can't replay the revealed text.

### After the layout

`TextBoxCore.OnDisplayTextLaidOut` runs after the pass of a user edit, and from the queued scroll. It measures the caret
column, scrolls to the caret, then calls `NotifyCaretLaidOut`, with which Win32 moves its system caret.

### Scrolling to the caret

`TextBoxCore.UpdateScrolling` needs the extent of the `ScrollViewer`, which only a layout pass updates. If the display
block still waits for its layout, the scroll is queued on the dispatcher. The queued callback attempts one layout pass.
If the block still isn't arranged, it is collapsed or detached. The callback never queues itself again: the scroll waits for the
first `LayoutUpdated` that finds the block arranged, which is when the `TextBox` is shown. Its measure isn't enough: a pass
measures the content of a collapsed parent, but doesn't arrange it.

## 4. Invariants

- A `Text` change callback never calls `UIElement.UpdateLayout`, directly or through `Select`.
- `ParsedText` of a `TextBox`'s display block always describes its current text, once it has been arranged.
- A queued scroll attempts at most one layout pass, and is not lost if that pass doesn't reach the `TextBox`.
- `TextChanged` is raised after the layout: `UpdateButtonStates` queues the scroll before `TextChanged` is queued.

## 5. Rejected alternatives

- **Tolerate the nested layout in `ItemsRepeater`.** The check is ported from WinUI and is right: its layout state is
  inconsistent during the change.
- **Keep the pass and ignore its failure, as WinUI does.** Sizes would stay up to date right after `Text` is set. But the pass
  would still stop halfway in the middle of a collection change, and would hide errors from the app's own layout code.
- **Skip the layout pass only while an `ItemsRepeater` processes a change.** This hides one symptom. Any other code that
  sets `Text` while it mutates the tree would still get a nested pass.
- **Delay the layout pass until `Select`.** `NumberBox` and `AutoSuggestBox` call `Select` right after they set `Text`, so
  the exception would only move.
- **Mark the user's edits with a flag that the `Text` callback reads.** Handlers that set `Text` during the edit can take
  the flag, and the layout would still run inside the callback.
- **Drop the synchronous pass for typing too.** Nothing in the issue needs it, and input method windows and caret
  scrolling read the layout within the same input event.

`RichEditBox` shares `TextBoxView` but renders its document itself. Its text changes didn't go through this pass.
