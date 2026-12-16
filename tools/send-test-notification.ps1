<#
.SYNOPSIS
    Sends test notifications to the Windows notification center (to try WacUI's panel).

.DESCRIPTION
    Shows ordinary Windows toasts on behalf of Windows PowerShell (documented
    ToastNotificationManager API, nothing to install, no admin rights). They appear in the
    notification center like any app's; clicking one in WacUI opens Windows PowerShell.

.PARAMETER Count
    Number of notifications to send (default 1).

.PARAMETER Title
    Title of the notifications (a number is added when several are sent).

.PARAMETER Text
    Text of the notifications.

.PARAMETER AppId
    AppUserModelID to send them as (default: Windows PowerShell). To see the Dock's badge on an
    app that is in the Dock, use its ID, e.g. MSEdge for Microsoft Edge.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools/send-test-notification.ps1 -Count 3

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools/send-test-notification.ps1 -Count 2 -AppId MSEdge
#>
param(
    [int]$Count = 1,
    [string]$Title = 'Notification de test',
    [string]$Text = 'Envoyée par tools/send-test-notification.ps1 pour essayer le centre de notifications de WacUI.',
    # AppUserModelID of the Windows PowerShell Start menu shortcut, present on every Windows.
    [string]$AppId = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
)

$ErrorActionPreference = 'Stop'
$null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
$null = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]

$notifier = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($appId)

for ($i = 1; $i -le $Count; $i++) {
    $name = if ($Count -gt 1) { "$Title $i" } else { $Title }
    $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
    $xml.LoadXml(("<toast><visual><binding template='ToastGeneric'><text>{0}</text><text>{1}</text></binding></visual></toast>" -f
        [System.Security.SecurityElement]::Escape($name), [System.Security.SecurityElement]::Escape($Text)))
    $notifier.Show([Windows.UI.Notifications.ToastNotification]::new($xml))
    Write-Host "Sent: $name"
}
