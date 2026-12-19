# A tiny WPF window that renders continuously (a presenting "game" for testing frame capture).
param([int]$Seconds = 60)
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$window = New-Object System.Windows.Window
$window.Title = 'Volt test spinner'
$window.Width = 400; $window.Height = 300
$canvas = New-Object System.Windows.Controls.Canvas
$rect = New-Object System.Windows.Shapes.Rectangle
$rect.Width = 120; $rect.Height = 120; $rect.Fill = [System.Windows.Media.Brushes]::OrangeRed
[System.Windows.Controls.Canvas]::SetLeft($rect, 140); [System.Windows.Controls.Canvas]::SetTop($rect, 80)
$rotate = New-Object System.Windows.Media.RotateTransform
$rect.RenderTransformOrigin = New-Object System.Windows.Point 0.5, 0.5
$rect.RenderTransform = $rotate
$canvas.Children.Add($rect) | Out-Null
$window.Content = $canvas
$sw = [Diagnostics.Stopwatch]::StartNew()
[System.Windows.Media.CompositionTarget]::add_Rendering({
    $rotate.Angle = $sw.Elapsed.TotalMilliseconds / 5
    if ($sw.Elapsed.TotalSeconds -gt $Seconds) { $window.Close() }
})
$window.ShowDialog() | Out-Null
