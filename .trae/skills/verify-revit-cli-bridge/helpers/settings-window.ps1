param(
    [Parameter(Mandatory=$true)][int]$TargetPid,
    [Parameter(Mandatory=$true)][ValidateSet('hwnd','edit','reset','yes')][string]$Action,
    [string]$ButtonName = '',
    [long]$DialogHwnd = 0,
    [string]$YesName = 'Yes',
    [string]$Key = 'default_timeout_seconds',
    [string]$Value = ''
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$A = [System.Windows.Automation.AutomationElement]
$S = [System.Windows.Automation.TreeScope]
$pidCond = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $TargetPid)

$window = $null
foreach ($w in $A::RootElement.FindAll($S::Children, $pidCond)) {
    if ($w.Current.Name -like 'Revit CLI Bridge*') { $window = $w }
}

switch ($Action) {
    'hwnd' {
        if (-not $window) { throw 'settings window not found' }
        "hwnd=$($window.Current.NativeWindowHandle)"
        "title=$($window.Current.Name)"
        $lang = $window.FindFirst($S::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, 'setting:language')))
        if ($lang) {
            "language selected=" + $lang.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()[0].Current.Name
        }
    }
    'edit' {
        if (-not $window) { throw 'settings window not found' }
        if ([string]::IsNullOrEmpty($Value)) { throw 'edit needs -Value' }
        $t = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
        if ($t.Current.CanResize) { $t.Resize(700, 1000); Start-Sleep -Milliseconds 800 }
        $box = $window.FindFirst($S::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, "setting:$Key")))
        if (-not $box) { throw "row 'setting:$Key' not found" }
        $box.SetFocus()
        Start-Sleep -Milliseconds 300
        $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Value)
        Start-Sleep -Milliseconds 300
        $search = $window.FindFirst($S::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, 'setting:search')))
        if ($search) { $search.SetFocus() }
        Start-Sleep -Milliseconds 1200
        "committed $Key=$Value; box now: " + $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    }
    'reset' {
        if (-not $window) { throw 'settings window not found' }
        if ([string]::IsNullOrEmpty($ButtonName)) { throw 'reset needs the localized -ButtonName' }
        $b = $window.FindFirst($S::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $ButtonName)))
        if (-not $b) { throw "button '$ButtonName' not found" }
        $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 1500
        $dialog = $null
        foreach ($w in $window.FindAll($S::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)))) {
            if ($w.Current.Name -eq $ButtonName) { $dialog = $w }
        }
        if ($dialog) { "dialog=$($dialog.Current.NativeWindowHandle)" } else { "dialog=0" }
    }
    'yes' {
        if ($DialogHwnd -eq 0) { throw 'yes needs -DialogHwnd from the reset action' }
        if (-not $window) { throw 'settings window not found' }
        $dialog = $null
        foreach ($w in $window.FindAll($S::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)))) {
            if ($w.Current.NativeWindowHandle -eq $DialogHwnd) { $dialog = $w }
        }
        if (-not $dialog) { throw 'confirm dialog not found' }
        $yesCond = New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $YesName)
        $yes = $dialog.FindFirst($S::Descendants, $yesCond)
        if (-not $yes) { throw "button '$YesName' not found in dialog" }
        $yes.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 2000
        $still = $null
        foreach ($w in $window.FindAll($S::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)))) {
            if ($w.Current.NativeWindowHandle -eq $DialogHwnd) { $still = $w }
        }
        "dialog still open=$([bool]$still)"
    }
}
