$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$apiExe = Join-Path $root 'src\Lunora.Dayline.Api\bin\Debug\net10.0\Lunora.Dayline.Api.exe'
if (!(Test-Path $apiExe)) { throw "API executable not found: $apiExe" }

$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$listener.Start(); $port = ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port; $listener.Stop()
$baseUrl = "http://127.0.0.1:$port"
$data = Join-Path ([IO.Path]::GetTempPath()) ("Lunora-Api-Integration-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $data -Force | Out-Null
$logOut = Join-Path $data 'api.stdout.log'; $logErr = Join-Path $data 'api.stderr.log'
$oldData = $env:LUNORA_DAYLINE_DATA_DIR; $oldUrl = $env:LUNORA_DAYLINE_API_URL
$proc = $null; $passed = 0; $failed = 0
function Assert([bool]$condition, [string]$message) {
    if (!$condition) { throw $message }
    $script:passed++; Write-Host "PASS  $message"
}
function Request([string]$method, [string]$path, $body = $null, [bool]$authorized = $true) {
    $headers = @{}; if ($authorized) { $headers.Authorization = "Bearer $script:token" }
    $params = @{ Uri = ($script:baseUrl + $path); Method = $method; Headers = $headers; ErrorAction = 'Stop'; UseBasicParsing = $true }
    if ($null -ne $body) { $params.ContentType = 'application/json'; $params.Body = ($body | ConvertTo-Json -Depth 20 -Compress) }
    try {
        $response = Invoke-WebRequest @params
        return [pscustomobject]@{ Status = [int]$response.StatusCode; Content = $response.Content }
    } catch {
        $status = 0; if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode }
        return [pscustomobject]@{ Status = $status; Content = '' }
    }
}
try {
    $env:LUNORA_DAYLINE_DATA_DIR = $data; $env:LUNORA_DAYLINE_API_URL = $baseUrl
    $proc = Start-Process -FilePath $apiExe -PassThru -WindowStyle Hidden -RedirectStandardOutput $logOut -RedirectStandardError $logErr
    $ready = $false
    for ($i = 0; $i -lt 60; $i++) {
        if ($proc.HasExited) { throw "API exited early. $((Get-Content $logErr -Raw -ErrorAction SilentlyContinue))" }
        try { $health = Invoke-RestMethod ($baseUrl + '/health') -TimeoutSec 2; if ($health.status -eq 'ready') { $ready = $true; break } } catch {}
        Start-Sleep -Milliseconds 250
    }
    Assert $ready 'API starts on an isolated test port and exposes health'
    $token = (Get-Content (Join-Path $data 'assistant.key') -Raw).Trim()
    $unauthorized = Request 'GET' '/api/tasks' $null $false
    Assert ($unauthorized.Status -eq 401) 'API rejects requests without a bearer token'
    $empty = Request 'GET' '/api/tasks'
    Assert ($empty.Status -eq 200 -and ($empty.Content.Trim() -eq '[]')) 'API returns an empty task collection for a fresh profile'

    $createdTask = Request 'POST' '/api/tasks' @{ title = 'API integration task'; estimateMinutes = 45 }
    Assert ($createdTask.Status -eq 201) 'API creates a task and returns HTTP 201'
    $task = $createdTask.Content | ConvertFrom-Json
    $taskId = $task.id
    $updatedTask = Request 'PATCH' ("/api/tasks/$taskId") @{ title = 'Updated API task' }
    Assert ($updatedTask.Status -eq 200 -and ($updatedTask.Content | ConvertFrom-Json).title -eq 'Updated API task') 'API updates an existing task'
    $missingTask = Request 'PATCH' ("/api/tasks/$([guid]::NewGuid())") @{ title = 'Missing' }
    Assert ($missingTask.Status -eq 404) 'API returns HTTP 404 for a missing task'

    $projectResponse = Request 'POST' '/api/projects' @{ name = 'API Test Project'; description = 'Temporary integration fixture' }
    Assert ($projectResponse.Status -eq 201) 'API creates a project'
    $project = $projectResponse.Content | ConvertFrom-Json
    $projectId = $project.id
    $linkedTaskResponse = Request 'POST' '/api/tasks' @{ title = 'Keep after project deletion'; project = 'API Test Project' }
    Assert ($linkedTaskResponse.Status -eq 201) 'API creates a task linked to the project by name'
    $nodeAResponse = Request 'POST' ("/api/projects/$projectId/canvas") @{ projectId = $projectId; kind = 'note'; title = 'First node' }
    $nodeBResponse = Request 'POST' ("/api/projects/$projectId/canvas") @{ projectId = $projectId; kind = 'task'; title = 'Second node' }
    Assert ($nodeAResponse.Status -eq 201 -and $nodeBResponse.Status -eq 201) 'API creates canvas nodes in the selected project'
    $nodeA = $nodeAResponse.Content | ConvertFrom-Json; $nodeB = $nodeBResponse.Content | ConvertFrom-Json
    $badEdge = Request 'POST' ("/api/projects/$projectId/canvas/connections") @{ projectId = $projectId; fromNodeId = [guid]::NewGuid(); toNodeId = $nodeB.id; label = 'invalid' }
    Assert ($badEdge.Status -eq 400) 'API rejects canvas connections with missing endpoints'
    $edge = Request 'POST' ("/api/projects/$projectId/canvas/connections") @{ projectId = $projectId; fromNodeId = $nodeA.id; toNodeId = $nodeB.id; label = 'valid' }
    Assert ($edge.Status -eq 201) 'API creates a valid canvas connection'
    $deleteNode = Request 'DELETE' ("/api/projects/$projectId/canvas/$($nodeA.id)")
    $edgesAfterDelete = Request 'GET' ("/api/projects/$projectId/canvas/connections")
    Assert ($deleteNode.Status -eq 204 -and ($edgesAfterDelete.Content.Trim() -eq '[]')) 'Deleting a canvas node also removes its connections'

    $deleteTask = Request 'DELETE' ("/api/tasks/$taskId")
    $tasksAfterDelete = Request 'GET' '/api/tasks'
    $remainingBeforeProjectDelete = @($tasksAfterDelete.Content | ConvertFrom-Json)[0]
    Assert ($deleteTask.Status -eq 204 -and $remainingBeforeProjectDelete.title -eq 'Keep after project deletion') 'API deletes only the selected task and preserves unrelated tasks'
    $deleteProject = Request 'DELETE' ("/api/projects/$projectId")
    $projectsAfterDelete = Request 'GET' '/api/projects'
    $tasksAfterProjectDelete = Request 'GET' '/api/tasks'
    $canvasAfterProjectDelete = Request 'GET' ("/api/projects/$projectId/canvas")
    $remainingTask = @($tasksAfterProjectDelete.Content | ConvertFrom-Json)[0]
    Assert ($deleteProject.Status -eq 204 -and ($projectsAfterDelete.Content.Trim() -eq '[]')) 'API deletes the project and its project record'
    Assert ($tasksAfterProjectDelete.Status -eq 200 -and $remainingTask.title -eq 'Keep after project deletion' -and $null -eq $remainingTask.project) 'API preserves project tasks and unlinks them on project deletion'
    Assert ($canvasAfterProjectDelete.Status -eq 200 -and ($canvasAfterProjectDelete.Content.Trim() -eq '[]')) 'API removes project canvas data on project deletion'

    Write-Host "API INTEGRATION: $passed checks passed."
} finally {
    if ($proc -and !$proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
    $env:LUNORA_DAYLINE_DATA_DIR = $oldData; $env:LUNORA_DAYLINE_API_URL = $oldUrl
    if (Test-Path $data) { Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue }
}