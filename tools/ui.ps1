#requires -Version 7.0

<#
.SYNOPSIS
Uses the windows of a running program on Windows, without the mouse and the keyboard.

.DESCRIPTION
It goes through UI Automation, which screen readers use, and posts messages to the window for the rest. The window can stay
behind others, so whoever works at the computer is not disturbed.

It takes its steps one after another, and ends at the first one that fails. These ask for something, and write a line of JSON:

  windows                  all windows of the program, also the hidden ones
  elements, elements:Button    what is in the visible windows, all of it or one kind
  texts                    the texts in them
  columns                  the columns of the list with their left edges and widths, in pixels
  value:<name>             what is in a box
  busy                     how many milliseconds the window needs for an answer

These do something:

  invoke:<name>            a button, or an item of a menu
  expand:<name>            a menu, or a list that opens
  select:<name>            a tab, or an item of a list
  toggle:<name>            a check box
  set:<name>=<text>        what is in a box
  row:<name>               selects a torrent in the list
  drag:<column>|<pixels>   makes a column wider or narrower
  click:<x>|<y>            a point of the window, in pixels
  tray, tray:left          the icon in the tray, with the right or the left button
  minimize, restore, close
  wait:<milliseconds>
  wait-for:<name>          until it is there, for half a minute at most
  picture:<file>           a picture of the largest visible window, a PNG file

A name can have the kind of the element before it when there are several with that name: ComboBox~Client

.EXAMPLE
pwsh tools/ui.ps1 1234 expand:File wait:300 texts picture:menu.png
#>
param(
    [Parameter(Mandatory)] [int]$Process,
    [Parameter(Mandatory, ValueFromRemainingArguments)] [string[]]$Steps
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing.Common
if (-not ('RatioMasterTools.Native' -as [type])) {
    Add-Type -TypeDefinition @'
namespace RatioMasterTools
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using System.Text;

    public sealed record Window(long Handle, bool Visible, string Kind, string Title, int Left, int Top, int Width, int Height);

    [StructLayout(LayoutKind.Sequential)]
    public struct Place { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Position { public int X, Y; }

    public static class Native
    {
        private delegate bool Visit(IntPtr window, IntPtr data);

        [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr first, IntPtr second);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);
        [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr window, ref Position position);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message, IntPtr first, IntPtr second, uint flags, uint milliseconds, out IntPtr result);
        [DllImport("user32.dll")] private static extern bool EnumWindows(Visit visit, IntPtr data);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Place place);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int size);

        public static List<Window> WindowsOf(int process)
        {
            var found = new List<Window>();
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var owner);
                if (owner == process)
                {
                    var (kind, title) = (new StringBuilder(300), new StringBuilder(300));
                    GetClassNameW(window, kind, 300);
                    GetWindowTextW(window, title, 300);
                    GetWindowRect(window, out var place);
                    found.Add(new Window(window, IsWindowVisible(window), kind.ToString(), title.ToString(), place.Left, place.Top, place.Right - place.Left, place.Bottom - place.Top));
                }

                return true;
            }, IntPtr.Zero);
            return found;
        }
    }
}
'@
}

# All places and sizes in real pixels, as the program itself has them.
[void][RatioMasterTools.Native]::SetThreadDpiAwarenessContext(-4)

$WM_NULL, $WM_SYSCOMMAND, $WM_MOUSEMOVE, $WM_LBUTTONDOWN, $WM_LBUTTONUP, $WM_RBUTTONUP = 0, 0x112, 0x200, 0x201, 0x202, 0x205
$SC_MINIMIZE, $SC_RESTORE, $SC_CLOSE = 0xF020, 0xF120, 0xF060
$PW_RENDERFULLCONTENT = 2

# What the icon in the tray sends to the program when something happens to it.
$TRAY_MESSAGE = 0x800

$automation = [System.Windows.Automation.AutomationElement]
$everything = [System.Windows.Automation.Condition]::TrueCondition
$descendants = [System.Windows.Automation.TreeScope]::Descendants

function Get-VisibleWindow {
    [RatioMasterTools.Native]::WindowsOf($Process) | Where-Object { $_.Visible -and $_.Kind -match 'Avalonia' }
}

function Get-FirstWindow {
    (Get-VisibleWindow | Select-Object -First 1) ?? $(throw 'The program has no visible window.')
}

function Get-Element([string]$Kind) {
    foreach ($window in Get-VisibleWindow) {
        $automation::FromHandle($window.Handle).FindAll($descendants, $everything) |
            Where-Object { -not $Kind -or (Get-Kind $_) -eq $Kind }
    }
}

function Get-Kind($Element) {
    $Element.Current.ControlType.ProgrammaticName -replace '^ControlType\.', ''
}

function Find-Element([string]$Name) {
    $kind = ''
    if ($Name -match '^(\w+)~(.*)$') { $kind, $Name = $Matches[1], $Matches[2] }
    Get-Element $kind | Where-Object { $Name -in $_.Current.Name, $_.Current.AutomationId } | Select-Object -First 1
}

function Get-Pattern([string]$Name, $Pattern) {
    $element = (Find-Element $Name) ?? $(throw "There is no $Name.")
    $element.GetCurrentPattern($Pattern)
}

function Get-Header {
    Get-Element 'HeaderItem' | Where-Object { $_.Current.BoundingRectangle.Width -gt 0 }
}

function Send-Message($Window, [int]$Message, [long]$First, [long]$Second) {
    [void][RatioMasterTools.Native]::PostMessageW($Window.Handle, $Message, $First, $Second)
}

# Presses the button at a point of the screen and lets go of it so many pixels further to the right. The messages have the place
# in the window, so the pointer itself stays where it is.
function Send-Drag($Window, [int]$X, [int]$Y, [int]$Distance) {
    $point = [RatioMasterTools.Position]@{ X = $X; Y = $Y }
    [void][RatioMasterTools.Native]::ScreenToClient($Window.Handle, [ref]$point)
    $at = { param($moved) ($point.Y -shl 16) -bor (($point.X + $moved) -band 0xFFFF) }
    Send-Message $Window $WM_MOUSEMOVE 0 (& $at 0)
    Send-Message $Window $WM_LBUTTONDOWN 1 (& $at 0)
    if ($Distance) { 1..5 | ForEach-Object { Send-Message $Window $WM_MOUSEMOVE 1 (& $at ([int]($Distance * $_ / 5))) } }
    Send-Message $Window $WM_LBUTTONUP 0 (& $at $Distance)
}

function Save-Picture([string]$Path) {
    $window = Get-VisibleWindow | Sort-Object { $_.Width * $_.Height } -Descending | Select-Object -First 1
    $picture = [System.Drawing.Bitmap]::new($window.Width, $window.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($picture)
    $target = $graphics.GetHdc()
    [void][RatioMasterTools.Native]::PrintWindow($window.Handle, $target, $PW_RENDERFULLCONTENT)
    $graphics.ReleaseHdc($target)
    $graphics.Dispose()
    $picture.Save($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path), [System.Drawing.Imaging.ImageFormat]::Png)
    $picture.Dispose()
}

function Wait-Element([string]$Name) {
    $end = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $end) {
        # An element can be gone while it is asked for its name.
        try { if (Find-Element $Name) { return } } catch [System.Windows.Automation.ElementNotAvailableException] { }
        Start-Sleep -Milliseconds 150
    }
    throw "There was no $Name within 30 seconds."
}

function Write-Answer($Answer) {
    ConvertTo-Json -InputObject $Answer -Compress -Depth 4
}

function Invoke-Step([string]$Name, [string]$Value) {
    switch ($Name) {
        'windows' { Write-Answer @([RatioMasterTools.Native]::WindowsOf($Process)) }
        'elements' {
            Write-Answer @(Get-Element $Value | ForEach-Object {
                [ordered]@{ kind = Get-Kind $_; name = $_.Current.Name; id = $_.Current.AutomationId; enabled = $_.Current.IsEnabled }
            })
        }
        'texts' { Write-Answer @(Get-Element 'Text' | ForEach-Object { $_.Current.Name }) }
        'columns' {
            $columns = [ordered]@{}
            Get-Header | ForEach-Object { $columns[$_.Current.Name] = [int]$_.Current.BoundingRectangle.Left, [int]$_.Current.BoundingRectangle.Width }
            Write-Answer $columns
        }
        'value' { Write-Answer (Get-Pattern $Value ([System.Windows.Automation.ValuePattern]::Pattern)).Current.Value }
        'busy' {
            $watch, $result = [System.Diagnostics.Stopwatch]::StartNew(), [IntPtr]::Zero
            [void][RatioMasterTools.Native]::SendMessageTimeoutW((Get-FirstWindow).Handle, $WM_NULL, 0, 0, 0, 60000, [ref]$result)
            Write-Answer $watch.ElapsedMilliseconds
        }
        'invoke' { (Get-Pattern $Value ([System.Windows.Automation.InvokePattern]::Pattern)).Invoke() }
        'expand' { (Get-Pattern $Value ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Expand() }
        'select' { (Get-Pattern $Value ([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() }
        'toggle' { (Get-Pattern $Value ([System.Windows.Automation.TogglePattern]::Pattern)).Toggle() }
        'set' {
            $box, $text = $Value.Split('=', 2)
            (Get-Pattern $box ([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($text)
        }
        'row' {
            $place = ((Find-Element "DataItem~$Value") ?? $(throw "There is no torrent $Value.")).Current.BoundingRectangle
            Send-Drag (Get-FirstWindow) ($place.Left + 20) ($place.Top + $place.Height / 2) 0
        }
        'drag' {
            $column, $distance = $Value.Split('|')
            $header = (Get-Header | Where-Object { $_.Current.Name -eq $column } | Select-Object -First 1) ?? $(throw "There is no column $column.")
            $place = $header.Current.BoundingRectangle
            Send-Drag (Get-FirstWindow) ($place.Right - 3) ($place.Top + $place.Height / 2) $distance
            Start-Sleep -Milliseconds 400
        }
        'click' {
            $window, $x, $y = @(Get-FirstWindow) + $Value.Split('|')
            Send-Drag $window ($window.Left + $x) ($window.Top + $y) 0
        }
        'tray' {
            $window = [RatioMasterTools.Native]::WindowsOf($Process) | Where-Object Kind -Match 'AvaloniaMessageWindow' | Select-Object -First 1
            Send-Message $window $TRAY_MESSAGE 1 ($Value -eq 'left' ? $WM_LBUTTONUP : $WM_RBUTTONUP)
        }
        'minimize' { Send-Message (Get-FirstWindow) $WM_SYSCOMMAND $SC_MINIMIZE 0 }
        'restore' { Send-Message (Get-FirstWindow) $WM_SYSCOMMAND $SC_RESTORE 0 }
        'close' { Send-Message (Get-FirstWindow) $WM_SYSCOMMAND $SC_CLOSE 0 }
        'wait' { Start-Sleep -Milliseconds ([int]$Value) }
        'wait-for' { Wait-Element $Value }
        'picture' { Save-Picture $Value }
        default { throw "There is no such step. Get-Help tools/ui.ps1 lists them." }
    }
}

foreach ($step in $Steps) {
    $name, $value = $step.Split(':', 2)
    try {
        Invoke-Step $name $value
    }
    catch {
        [Console]::Error.WriteLine("${step}: $($_.Exception.Message)")
        exit 1
    }
}
