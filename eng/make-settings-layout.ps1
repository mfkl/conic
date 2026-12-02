#requires -Version 7.0
# Regenerates src/Conic.Core/ViewModels/SettingsLayout.g.cs from the
# Avalonia app's Settings view (src/Conic/Views/SettingsView.axaml on main):
# each section and row, with its label, badge, help and binding, becomes a
# descriptor every platform builds its native Settings from. Rows the
# script can't read (composites) are listed as "manual" in the output and
# kept by hand in SettingsLayout.Manual.cs.
[CmdletBinding()]
param(
    [string] $Source,
    [string] $Revision = 'main'
)

$ErrorActionPreference = 'Stop'
$productRoot = Split-Path $PSScriptRoot -Parent
if (-not $Source) {
    $Source = Join-Path ([IO.Path]::GetTempPath()) 'conic-SettingsView.axaml'
    & git -C $productRoot show "${Revision}:src/Conic/Views/SettingsView.axaml" | Set-Content -LiteralPath $Source -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw "git could not read SettingsView.axaml at $Revision." }
}

[xml]$document = Get-Content -LiteralPath $Source -Raw
$ns = [Xml.XmlNamespaceManager]::new($document.NameTable)
$ns.AddNamespace('a', 'https://github.com/avaloniaui')
$ns.AddNamespace('c', 'clr-namespace:Conic.Controls')

# Sections whose page the theme removed, and rows the platform apps no longer show.
$skippedPages = @('General')
$skippedSections = @('Interface › Layout')  # Density, removed with the app's own theme

function Literal([string] $text) {
    if ($null -eq $text -or $text.Length -eq 0) { return 'null' }
    '"' + $text.Replace('\', '\\').Replace('"', '\"') + '"'
}

# "{Binding X}" or "{Binding !X}" as a lambda over the settings view model; null for none.
function Condition([string] $binding) {
    if (-not $binding) { return $null }
    if ($binding -match '^\{Binding (!?)(\w+)\}$') { return "settings => $($Matches[1])settings.$($Matches[2])" }
    throw "Unsupported condition binding $binding."
}

function Path([string] $binding) {
    if ($binding -match '^\{Binding (\w+)(, [^}]*)?\}$') { return $Matches[1] }
    return $null
}

function Number([string] $value) {
    if (-not $value) { return $null }
    [double]::Parse($value, [Globalization.CultureInfo]::InvariantCulture).ToString('R', [Globalization.CultureInfo]::InvariantCulture)
}

function Row($row) {
    $label = Literal $row.Label
    $badge = Literal $row.Badge
    $help = Literal $row.Help
    $control = $row.ChildNodes | Where-Object { $_.NodeType -eq 'Element' } | Select-Object -First 1
    $enabled = Condition $control.IsEnabled
    $text = switch ($control.LocalName) {
        'CheckBox' {
            $p = Path $control.IsChecked
            if ($p) { "Toggle($label, $badge, $help, settings => settings.$p, (settings, value) => settings.$p = value)" }
        }
        'ComboBox' {
            $items = Path $control.ItemsSource
            $selected = Path $control.SelectedItem
            if ($items -and $selected) { "Choice($label, $badge, $help, settings => settings.$items, settings => settings.$selected, (settings, value) => settings.$selected = value)" }
        }
        'NumericUpDown' {
            $p = Path $control.Value
            $increment = if ($control.Increment) { Number $control.Increment } else { '1' }
            $maximum = Path $control.Maximum
            if ($p -and $maximum) {
                "Number($label, $badge, $help, $(Number $control.Minimum), double.MaxValue, $increment, settings => settings.$p, (settings, value) => settings.$p = value) with { DynamicMaximum = settings => (double)settings.$maximum }"
            }
            elseif ($p) {
                "Number($label, $badge, $help, $(Number $control.Minimum), $(Number $control.Maximum), $increment, settings => settings.$p, (settings, value) => settings.$p = value)"
            }
        }
        'TextBox' {
            $p = Path $control.Text
            $extras = @()
            if ($control.PlaceholderText) { $extras += "Placeholder = $(Literal $control.PlaceholderText)" }
            if ($control.PasswordChar) { $extras += 'IsPassword = true' }
            if ($control.InnerXml -match 'colorSwatch') { $extras += 'IsColor = true' }
            if ($p) { "Text($label, $badge, $help, settings => settings.$p, (settings, value) => settings.$p = value)" + $(if ($extras) { " with { $($extras -join ', ') }" } else { '' }) }
        }
        'Grid' {
            $slider = $control.SelectSingleNode('a:Slider', $ns)
            $readout = $control.SelectSingleNode('a:TextBlock', $ns)
            if ($slider -and $readout -and $readout.Text -match "StringFormat='\{\}(.+)'\}$") {
                $format = Literal $Matches[1]
                $p = Path $slider.Value
                $enabled = Condition $slider.IsEnabled
                if ($p) { "Slider($label, $badge, $help, $(Number $slider.Minimum), $(Number $slider.Maximum), $format, settings => settings.$p, (settings, value) => settings.$p = value)" }
            }
        }
        'Button' {
            if ($control.Command -match '^\{Binding (\w+)\}$') { "Action($label, $badge, $help, $(Literal $control.Content), settings => settings.$($Matches[1]))" }
        }
    }
    if (-not $text) { return $null }
    $with = @()
    if ($row.IsVisible) { $with += "Visible = $(Condition $row.IsVisible)" }
    if ($enabled) { $with += "Enabled = $enabled" }
    if ($with) { $text = "$text with { $($with -join ', ') }" }
    return $text
}

$lines = [Collections.Generic.List[string]]::new()
$lines.Add('// <auto-generated> by eng/make-settings-layout.ps1 from the Avalonia app''s')
$lines.Add('// SettingsView.axaml. Regenerate rather than edit; hand-written rows are in')
$lines.Add('// SettingsLayout.Manual.cs.')
$lines.Add('namespace Conic.ViewModels;')
$lines.Add('')
$lines.Add('internal static partial class SettingsLayout')
$lines.Add('{')
$lines.Add('    private static IReadOnlyList<SettingSection> Generated() =>')
$lines.Add('    [')
$manual = [Collections.Generic.List[string]]::new()
$rowCount = 0
foreach ($section in $document.SelectNodes('//a:StackPanel[contains(@Classes,"settingsSection")]', $ns)) {
    $title = $section.SelectSingleNode('a:TextBlock', $ns).Text
    $visible = $null
    switch -Regex ($section.IsVisible) {
        '^\{Binding Is(\w+)\}$' { $page = $Matches[1] }
        '^\{Binding Shows(\w+)OnNetwork\}$' { $page = 'Network'; $visible = "settings => settings.Shows$($Matches[1])" }
        default { throw "Unsupported section visibility $($section.IsVisible)." }
    }
    if ($page -in $skippedPages -or "$page › $title" -in $skippedSections) { continue }
    $rows = [Collections.Generic.List[string]]::new()
    foreach ($row in $section.SelectNodes('.//c:SettingRow', $ns)) {
        $text = Row $row
        if ($text) { $rows.Add("            $text,"); $rowCount++ }
        else {
            $rows.Add("            .. Manual(`"$page`", `"$title`", $(Literal $row.Label)),")
            $manual.Add("$page › $title › $($row.Label)")
        }
    }
    $sectionText = "        new SettingSection(`"$page`", $(Literal $title),"
    $lines.Add($sectionText)
    $lines.Add('        [')
    foreach ($row in $rows) { $lines.Add($row) }
    $lines.Add('        ])' + $(if ($visible) { " { Visible = $visible }," } else { ',' }))
}
$lines.Add('    ];')
$lines.Add('}')
$output = Join-Path $productRoot 'src/Conic.Core/ViewModels/SettingsLayout.g.cs'
[IO.File]::WriteAllLines($output, [string[]]$lines)
"$rowCount rows written to $output; manual rows:"
$manual | ForEach-Object { "  $_" }
