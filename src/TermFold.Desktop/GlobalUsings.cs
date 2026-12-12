// TermFold builds its UI from AtomUI controls only; there is no FluentTheme, so a stock Avalonia Button, CheckBox,
// menu or tool tip would render without a template. These aliases make the plain names resolve to the AtomUI
// controls in every file, so `new Button()` or `ToolTip.SetTip(...)` can never silently pick the Avalonia type.
// Aliases win over the `using Avalonia.Controls;` namespace import in each file.
global using Button = AtomUI.Desktop.Controls.Button;
global using CheckBox = AtomUI.Desktop.Controls.CheckBox;
global using ContextMenu = AtomUI.Desktop.Controls.ContextMenu;
global using MenuItem = AtomUI.Desktop.Controls.MenuItem;
global using ProgressBar = AtomUI.Desktop.Controls.ProgressBar;
global using Separator = AtomUI.Desktop.Controls.Separator;
global using ToolTip = AtomUI.Desktop.Controls.ToolTip;
global using Window = AtomUI.Desktop.Controls.Window;
global using TextBlock = AtomUI.Desktop.Controls.TextBlock;
// The Avalonia base type of LineEdit and TextArea, used to find or type any text input. TermFold never creates
// one directly: single-line fields are LineEdit, multi-line fields TextArea.
global using TextBox = Avalonia.Controls.TextBox;
global using ScrollViewer = AtomUI.Desktop.Controls.ScrollViewer;
