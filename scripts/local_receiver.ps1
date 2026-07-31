$listener = New-Object System.Net.HttpListener
$listener.Prefixes.Add('http://localhost:5006/')
$listener.Start()
Write-Host "Listening on http://localhost:5005/ - waiting for POST..."
while ($true) {
    $context = $listener.GetContext()
    $req = $context.Request
    if ($req.HttpMethod -eq 'POST') {
        $reader = New-Object System.IO.StreamReader($req.InputStream)
        $body = $reader.ReadToEnd()
        Write-Host "=== Received POST ==="
        Write-Host $body
        Write-Host "=== End POST ==="
    }
    $resp = $context.Response
    $resp.StatusCode = 200
    $resp.Close()
}
