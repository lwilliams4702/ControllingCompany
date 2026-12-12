Add-Type -Path "$Core\Mono.Cecil.dll"
$refDir=New-Item -ItemType Directory -Force 'work\refs'
$publicRef=Join-Path $refDir.FullName 'Assembly-CSharp.dll'
$resolver=New-Object Mono.Cecil.DefaultAssemblyResolver
$resolver.AddSearchDirectory($managed)
$reader=New-Object Mono.Cecil.ReaderParameters
$reader.AssemblyResolver=$resolver
$assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$managed\Assembly-CSharp.dll",$reader)
try {
    foreach($type in $assembly.MainModule.Types){
        foreach($method in $type.Methods){
            if(!$method.IsPublic -and !$method.IsConstructor){$method.IsPublic=$true}
        }
        foreach($field in $type.Fields){
            if(!$field.IsPublic){$field.IsPublic=$true}
        }
    }
    $assembly.Write($publicRef)
} finally {$assembly.Dispose()}

