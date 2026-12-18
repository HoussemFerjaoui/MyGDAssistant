$ErrorActionPreference='Stop'
Add-Type -AssemblyName WindowsBase,PresentationCore,PresentationFramework
# Run pwsh -STA -File scripts/build-icon.ps1 from the repository root.
# Draw only the compass paths and ring. Never execute or load the application.
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$app = Join-Path $root 'src/GrimDawnCompanion.App'
$assets = Join-Path $app 'Assets'
$media = Join-Path $root 'media'
[xml]$x=[IO.File]::ReadAllText((Join-Path $app 'MainWindow.xaml'))
$c=$x.SelectSingleNode("(//*[local-name()='Canvas' and @Width='24' and @Height='24'])[1]")
if (!$c -or $c.ChildNodes.Count -ne 4) { throw "Unexpected compass artwork" }
function New-CompassIconFrame([int]$size){
  $v=[Windows.Media.DrawingVisual]::new()
  $d=$v.RenderOpen()
  $s=$size / 28.0
  $d.PushTransform([Windows.Media.ScaleTransform]::new($s,$s))
  $d.DrawEllipse([Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString('#0E202D')),$null,[Windows.Point]::new(14,14),13.95,13.95)
  $d.PushTransform([Windows.Media.TranslateTransform]::new(2,2))
  foreach ($element in $c.ChildNodes) {
      if ($element.LocalName -eq 'Ellipse') {
          $pen=[Windows.Media.Pen]::new([Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($element.Stroke)),1.25)
          $d.DrawEllipse($null,$pen,[Windows.Point]::new(12,12),8.8,8.8)
      } else {
          $brush=[Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($element.Fill))
          $d.DrawGeometry($brush,$null,[Windows.Media.Geometry]::Parse($element.Data))
      }
  }
  $d.Pop()
  $d.Pop()
  $d.Close()
  $bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
  $bmp.Render($v)
  $e=[Windows.Media.Imaging.PngBitmapEncoder]::new()
  $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
  $stream=[IO.MemoryStream]::new()
  $e.Save($stream)
  return ,$stream.ToArray()
}
$sizes=16,20,24,32,40,48,64,96,128,256
$frames=@{}
foreach($s in $sizes){$frames[$s]=New-CompassIconFrame $s}
$stream=[IO.MemoryStream]::new()
$w=[IO.BinaryWriter]::new($stream)
$w.Write([uint16]0)
$w.Write([uint16]1)
$w.Write([uint16]$sizes.Count)
$offset=6+16*$sizes.Count
foreach($s in $sizes){
  $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([uint16]0)
  $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$frames[$s].Length)
  $w.Write([uint32]$offset); $offset+=$frames[$s].Length
}
foreach($s in $sizes){ $w.Write([byte[]]$frames[$s]) }
$w.Flush()
[IO.File]::WriteAllBytes((Join-Path $assets 'MyGDAssistant.ico'),$stream.ToArray())
[IO.File]::WriteAllBytes((Join-Path $media 'compass.png'),$frames[256])
$icon=[Windows.Media.Imaging.IconBitmapDecoder]::new([Uri]::new((Join-Path $assets 'MyGDAssistant.ico')),[Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,[Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
$icon.Frames | Select-Object -ExpandProperty PixelWidth
