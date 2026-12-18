Add-Type -AssemblyName PresentationFramework
$xaml=Get-Content -Raw ./src/App.xaml
$xaml=$xaml.Substring($xaml.IndexOf('<Application.Resources>')+23).Split('</Application.Resources>')[0]
$xaml='<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">'+$xaml+'</ResourceDictionary>'
$xaml=$xaml.Replace('Property="IsMouseOver" Value="True"','Property="Tag" Value="hover"')
$btn=[Windows.Controls.Button]::new()
$btn.Resources=[Windows.Markup.XamlReader]::Parse($xaml)
$btn.Style=$btn.Resources[[Windows.Controls.Button]]
$btn.Content='Agent  官方订阅'
$btn.Width=180
$btn.Height=50
function InkCount {
  $btn.Measure([Windows.Size]::new(180,50))
  $btn.Arrange([Windows.Rect]::new(0,0,180,50))
  $btn.UpdateLayout()
  $image=[Windows.Media.Imaging.RenderTargetBitmap]::new(180,50,96,96,[Windows.Media.PixelFormats]::Pbgra32)
  $image.Render($btn)
  $pixels=[byte[]]::new(36000)
  $image.CopyPixels($pixels,720,0)
  $n=0
  for($i=0;$i -lt 36000;$i+=4){if($pixels[$i+3] -gt 220 -and $pixels[$i+2] -lt 120){$n++}}
  return $n
}
$before=InkCount
$btn.Tag='hover'
$after=InkCount
Write-Host "Ink pixels $before -> $after"
if($before -lt 30 -or $after -lt $before*0.65){throw 'Hover text lost'}
