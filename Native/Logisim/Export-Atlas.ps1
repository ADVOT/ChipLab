#Requires -Version 7.2
[CmdletBinding()]
param(
    [string]$Jar=$env:CHIPLAB_LOGISIM,
    [string]$Models=(Join-Path (Split-Path -Parent $PSScriptRoot) 'Models'),
    [ValidateSet("cpu","pipe","lru","corex","pipex","wired","blocks","soc")]
    [string[]]$Design=@("cpu","pipe","lru","corex","pipex","wired","blocks","soc"),
    [switch]$ExtractTopology,
    [switch]$InspectOnly
)
$ErrorActionPreference='Stop'
$Models=(Get-Item -LiteralPath $Models).FullName
$names=@{cpu='CPU-rfinal(back_up).circ';pipe='CPU-Pipeline.circ';wired='CPU-Pipeline-Wired.circ';blocks='CPU-Pipeline-Modules.circ';soc='Pipeline-SoC.circ';lru='Cache-LRU-课下底版.circ';corex='Single-System.circ';pipex='Pipeline-System.circ'}
function Get-AtlasHash([string]$File){
    (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash
}
function Confirm-AtlasStream([string]$File,[string]$Source,[string]$Topology){
    $f=[IO.File]::OpenRead($File)
    try {
        $z=[IO.Compression.GZipStream]::new($f,[IO.Compression.CompressionMode]::Decompress)
        try {
            [byte[]]$bytes=[byte[]]::new(72)
            $read=0
            while($read -lt $bytes.Length){
                $n=$z.Read($bytes,$read,$bytes.Length-$read)
                if(-not $n){throw "Truncated vector header in $File"}
                $read+=$n
            }
            if([Text.Encoding]::ASCII.GetString($bytes,0,8) -cne 'CLVECT02' -or
               [Convert]::ToHexString($bytes,8,32) -ne $Source -or
               [Convert]::ToHexString($bytes,40,32) -ne $Topology){
                throw "Vector source or topology differs from $File"
            }
            $z.CopyTo([IO.Stream]::Null)
        } finally {$z.Dispose()}
    } finally {$f.Dispose()}
}
if(-not $InspectOnly){
    if(-not $Jar){throw 'Supply -Jar <logisim-2.7.1.jar> or set CHIPLAB_LOGISIM'}
    $Jar=(Get-Item -LiteralPath $Jar).FullName
    if((Get-AtlasHash $Jar) -ne '362A78C12AD18C203FED868872C4A01CD9C12141379D92E892BBE2C37E627BC2'){
        Write-Warning 'Different Logisim build. This reader uses the internal 2.7.1 API. Recheck thread IDs and symbol order before publishing.'
    }
    $out=Join-Path $PSScriptRoot 'bin'
    [void][IO.Directory]::CreateDirectory($out)
    $classpath=$out+[IO.Path]::PathSeparator+$Jar
    & javac -encoding UTF-8 -classpath $Jar -d $out (Join-Path $PSScriptRoot 'CircuitVectors.java') (Join-Path $PSScriptRoot 'Extract.java')
    if($LASTEXITCODE){throw 'Failed to compile Logisim reader'}
}
foreach($id in $Design){
    $file=$names[$id]
    $source=Join-Path $Models $file
    $topology=Join-Path $Models "$id.json"
    $vector=Join-Path $Models "$id.vectors.gz"
    $original=Get-AtlasHash $source
    if($ExtractTopology -and -not $InspectOnly){
        & java '-Xmx1400m' '-Dfile.encoding=UTF-8' -cp $classpath com.cburch.logisim.circuit.Extract $source $Models $id skipRaster
        if($LASTEXITCODE){throw "Failed to read threads from $file"}
    }
    $input=[IO.StreamReader]::new($topology)
    try{
        [char[]]$head=[char[]]::new(2048)
        $size=$input.ReadBlock($head,0,$head.Length)
        $chunk=[string]::new($head,0,$size)
        if(-not $chunk.Contains('"original":"'+$file+'"') -or
            -not $chunk.Contains('"sha256":"'+$original.ToLowerInvariant()+'"')){
            throw "$id.json is from another revision of $file. Re-import the matching design first."
        }
    } finally {$input.Dispose()}
    if(-not $InspectOnly){
        & java '-Xmx1400m' '-Dfile.encoding=UTF-8' -cp $classpath com.cburch.logisim.circuit.CircuitVectors $Models $id $file
        if($LASTEXITCODE){throw "Failed to draw $file"}
    }
    $threads=Get-AtlasHash $topology
    Confirm-AtlasStream $vector $original $threads
    if($id -in @('wired','blocks','soc')){
        $binding=Get-Content -LiteralPath (Join-Path $Models "$id.binding.json") -Raw | ConvertFrom-Json -AsHashtable
        $circuit=if($id -eq 'wired'){$binding.wired}else{$binding.modules}
        if($binding.drawing -ne $threads -or $circuit -ne $original -or
           $binding.reference -ne (Get-AtlasHash (Join-Path $Models 'pipe.json')) -or
           $binding.source -ne (Get-AtlasHash (Join-Path $Models 'CPU-Pipeline.circ'))){
            throw "$id bindings differ from the locked circuit or the vector sheet."
        }
        if($id -eq 'soc' -and ($binding.lru -ne (Get-AtlasHash (Join-Path $Models 'lru.json')) -or
           $binding.extension -ne (Get-AtlasHash (Join-Path $Models 'Pipeline-System.circ')))){
            throw 'SoC attachment revision differs from the Cache or pipex extension.'
        }
    }
    Write-Output "PASS $id  source $original  vector $(Get-AtlasHash $vector)"
}
