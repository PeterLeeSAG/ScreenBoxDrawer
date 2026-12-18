# Screen Capture Mode

## Purpose

Screen capture mode lets the user freeze a rectangular part of the desktop and
annotate that frozen image without the underlying applications changing. It is
intended for creating a quick screenshot with visual explanations during
support, demonstrations, and screen recordings.

## User workflow

1. Press the configured **Capture screen** global shortcut to enter capture
   mode. Pressing the same shortcut again exits capture mode.
2. The current virtual desktop is captured once and shown under a dim layer.
3. Hold the left mouse button and drag a rectangle around the area to capture.
   Release the button to finish the selection.
4. The selected rectangle remains visible as a still image from the capture
   moment. The rest of the desktop remains dimmed.
5. Choose a markup tool and drag inside the selected image:
   - **Line** draws a straight line.
   - **Arrow** draws a shaft and arrowhead.
   - **Box** draws a rectangular outline.
   - **Circle** draws an ellipse outline.
   - **Mosaic** covers a dragged rectangular area with a pixelated effect.
   - **Brush** draws freehand strokes.
   - **Text** inserts text by clicking inside the capture and typing.
   - **OCR** recognizes text in the selected capture area with
     `Windows.Media.Ocr.OcrEngine` and adds each recognized line as an editable
     text item at the detected position. The recognized lines are also copied
     to the Windows clipboard in line order.
   - The OCR engine can use an installed Windows OCR language pack selected
     in Settings. Automatic mode runs suitable recognizers and scores their
     coverage; Hong Kong, Taiwan, and Macau prefer Traditional Chinese, while
     mainland China and Singapore prefer Simplified Chinese. Unicode OCR,
     including Chinese, Japanese, and Korean, requires its matching language
     pack.
   - **Select** chooses an existing markup item.
   - **Move** drags the selected item within the captured rectangle.
     Mosaic areas are regenerated from the frozen screenshot at the moved
     location instead of carrying their original pixelated bitmap.
   - **Delete** removes the selected item.
   - **Undo** reverses the latest completed editing action.
   - **Redo** restores an undone editing action.
   - Double-click text markup to re-edit it.
   - Changing color, thickness, or text size applies to the selected item.
   - The toolbar provides drawing thickness, text font size, and color
     controls.
   - The text font-size menu is drawn in the capture-window overlay, outside
     the toolbox border. It opens below or above the size button, stays within
     the capture desktop bounds, and does not use a native window dropdown.
   The toolbar is placed below the selected rectangle first. If that space is
   too close to the bottom edge, it moves above the rectangle and then to a
   side if necessary.
6. Markup is clipped to the selected rectangle and remains on the frozen
   image.
7. Add, move, delete, text-edit, and style actions can be reversed with
   **Undo** or `Ctrl+Z` and restored with **Redo**, `Ctrl+Y`, or
   `Ctrl+Shift+Z`. Press Delete or Backspace while an item is selected to remove
   it.
8. **Copy** or the app-image icon places the selected image and its markup on
   the clipboard. The green check copies and closes capture mode. **Close**
   exits capture mode without changing the desktop.
9. **Save** writes the annotated capture to the configured capture save folder.
   **Save As** opens the Windows file browser so a name and location can be
   chosen. The save folder is configured in the Settings window.

Press **Escape** at any time to cancel capture mode and discard the current
selection and markup.

## Configuration

The capture shortcut is configurable in the notification-area **Settings**
window. The default is `Ctrl+Shift+S`. It must be different from the box,
arrow, and clear shortcuts and must contain at least one modifier key.
Capture mode can be enabled or disabled from Settings. The shortcut and tray
action are unavailable while it is disabled.

## Visual behavior

- The desktop is captured before the capture overlay is displayed.
- The displayed image does not refresh while the user selects or annotates.
- The dimmed area prevents the selection target from being confused with the
  live desktop.
- The capture uses the complete Windows virtual desktop, including monitors
  with negative screen coordinates. Selection cropping is calculated in
  physical screen pixels so a rectangle can cross monitor boundaries.
- Capture geometry uses separate WPF and bitmap coordinate systems. WPF
  device-independent pixels position the overlay, selection border, markup
  canvas, and toolbar. The selected image and red selection border are direct
  children of an absolute `Canvas`, so `Canvas.SetLeft` and `Canvas.SetTop`
  place them at the drag location instead of in the Grid center.
- The crop rectangle is calculated from Win32 physical cursor positions and
  the captured virtual-desktop origin. It is not mapped through WPF mouse
  DPI or a desktop-wide scaling transform.
- Selection and markup positions come directly from WPF mouse
  `GetPosition(RootGrid)` events. This prevents a desktop-wide DPI transform
  from moving the selected area toward a monitor center.
- The toolbar is centered over the selection and constrained to the virtual
  desktop root. It tries below first, then above, then left or right, before
  applying an edge margin.
- The existing box and arrow drawing overlay is suspended while capture mode
  is active.
- Escape, Close, and the capture shortcut restore the normal click-through
  drawing mode.

## Implementation phases

1. Add the persisted capture shortcut and register it with the existing
   `RegisterHotKey` infrastructure.
2. Add a dedicated full-screen WPF capture window that captures and displays a
   static virtual-desktop image.
3. Add rectangle selection and the dimmed/un-dimmed selected-region display.
4. Add line, box, and circle markup tools, clipboard export, cancel behavior,
   and lifecycle cleanup.
5. Build the application, run focused interaction checks, and update the
   project README.
