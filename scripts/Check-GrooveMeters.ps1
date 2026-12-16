# Verify the 1180 by 770 meter fixture captures at 96 DPI without starting the app.
param([Parameter(Mandatory)][string]$Fixture)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$checks=foreach($row in (Get-Content (Join-Path $Fixture 'angles.json') -Raw | ConvertFrom-Json)){
 $img=[Drawing.Bitmap]::new((Join-Path $Fixture "vu-$($row.name).png"))
 try{
 foreach($side in 'left','right'){
 $cx=if($side -eq 'left'){511.5}else{652.5}
 $best=-1
 foreach($angle in -44..44){
 $theta=$angle*[Math]::PI/180
 $score=0
 foreach($r in 25..61){
 $x=[int]($cx+.85*$r*[Math]::Sin($theta))
 $y=[int](64.5+84/82*(94-$r*[Math]::Cos($theta)))
 $score+=255-$img.GetPixel($x,$y).R
 }
 if($score -gt $best){$best=$score;$measured=$angle}
 }
 [pscustomobject]@{name=$row.name;channel=$side;drawing=$row.$side;pixel=$measured;delta=[Math]::Abs($measured-$row.$side)}
 }
 }finally{$img.Dispose()}
}
if($checks.Count -ne 28 -or ($checks | Where-Object delta -gt 3)){throw 'Meter drawings and pixel angles disagree'}
$checks
