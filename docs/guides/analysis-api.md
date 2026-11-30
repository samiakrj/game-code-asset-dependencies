# Analysis API

The Analysis API creates asset graphs, code graphs, and code-to-asset edges through local HTTP requests.
It uses a connected Unity Editor or starts Unity in the background.

## Run

From the repository root, run:

```sh
dotnet run --project src/AnalysisApi
```

1. Open `http://127.0.0.1:5288/swagger`.
2. Expand an operation.
3. Click **Try it out**.
4. Enter the parameters or request body.
5. Click **Execute**.

These requests use the running API. An analysis request can start Unity.
The API includes the Swagger UI files.
The OpenAPI 3.1 document is at `/openapi/v1.json`.

Keep the API on its default loopback address.
A loopback address accepts connections from the same computer.
The API accepts local project paths and starts local Editor processes.

Project paths must refer to local folders.
Browser requests must use the API origin or an allowed GUI origin.
An origin contains the protocol, host, and port.
Desktop and CLI clients can omit the `Origin` header.
See [Configuration](#configuration) for browser settings.

## Project prerequisites

1. Install the Editor version in `ProjectSettings/ProjectVersion.txt` through Unity Hub.
2. Save scene, prefab, and asset changes.
3. Stop Play Mode.
4. If the project has no exporter package, close Unity before the first extraction request.

You can supply `unityEditorPath` to select the matching Editor executable.

The API installs a missing exporter under `Packages/com.gamedev.asset-dependency-visualizer`.
It uses existing embedded or declared installations.
Unity updates package data during import.

The installed package stays in the project after extraction.
To remove it, see [Remove the exporter and saved data](#remove-the-exporter-and-saved-data).

An open Editor must compile the exporter and finish importing before it can accept a request.
The API returns 409 when an open Editor has no active connection.

The API build and publish outputs include a `UnityExporter` folder.
Keep this folder beside the API executable when you distribute the API.
For standalone Unity or CLI use, install the local package through Unity Package Manager.

## Analyze and retrieve graphs

1. Check the project with `GET /api/unity/project?projectPath=...`.
2. Send this body to `POST /api/unity/analysis`:

   ```json
   { "projectPath": "C:/Games/MyGame", "unityEditorPath": null, "rebuild": false }
   ```

3. Read the response for output paths, counts, `durationSeconds`, `reusedGraphs`, and `stages`.
4. Download each required graph through the routes below.

URL-encode the `projectPath` query value.
The response includes a summary for each of the three graphs.
The first Unity import can take minutes.
Use a client timeout that allows the import to finish.

For example, run these PowerShell commands:

```powershell
$project = "C:/Games/MyGame"
$body = @{ projectPath = $project } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri http://127.0.0.1:5288/api/unity/analysis -ContentType application/json -Body $body
Invoke-RestMethod "http://127.0.0.1:5288/api/unity/code-graph?projectPath=$([uri]::EscapeDataString($project))"
```

| Method and path | Result |
| --- | --- |
| `GET /api/health` | API health. |
| `GET /api/unity/editors` | Installed Editor versions and paths. |
| `GET /api/unity/project?projectPath=` | Project requirements, output files, `snapshot`, and `changes`. |
| `POST /api/unity/analysis` | Create all three graphs. |
| `GET /api/unity/analysis/progress?projectPath=` | The stage and the estimated time left of the running analysis. See [Progress](#progress). |
| `GET /api/unity/asset-graph?projectPath=&snapshotId=` | Download the asset graph. |
| `GET /api/unity/code-graph?projectPath=&snapshotId=` | Download the code graph. |
| `GET /api/unity/code-asset-edges?projectPath=&snapshotId=` | Download code-to-asset edges and diagnostics. |
| `GET /api/unity/diff?projectPath=&kind=` | Added and removed nodes and edges. `kind` is `AssetGraph`, `CodeGraph`, or `CodeAssetEdges`. |
| `GET /api/unity/changes?projectPath=&source=&snapshotId=` | Files that git changed and the matching nodes. See [Git changes](#git-changes). |
| `GET /api/unity/commits?projectPath=` | The newest 100 commits that changed files in the project folder, newest first. |
| `DELETE /api/unity/project/data?projectPath=` | Delete the saved graphs and the cached Roslyn results. Returns 204. |
| `DELETE /api/unity/exporter?projectPath=` | Delete the exporter that the API installed. Returns 204. |

The analysis route accepts the project body shown above.
The download routes use the published set. Set `snapshotId` to download the three graphs of one set.
Then another analysis cannot give you graphs from two sets.
See the [extractor guide](code-extraction.md#cross-graph-json-contract) for graph formats and supported references.

### Reuse of current graphs

The API records a **fingerprint** of `Assets/`, `Packages/`, `ProjectSettings/`, and local `file:` packages.
The fingerprint uses file paths, sizes, and write times.
The API compares it with the fingerprint of the published graphs:

| `changes` | Change | Work |
| --- | --- | --- |
| `None` | No change. | None. The API returns the published graphs. |
| `Code` | C# file contents only. | Roslyn only. |
| `Full` | Other files, or a different Editor or API build. | Unity and Roslyn. |

Set `rebuild` to `true` to run Unity and Roslyn for all graphs.
Use `rebuild` after you rename a serialized field.

`reusedGraphs` lists the graphs that the API did not create again.
`stages` gives the time of each stage in seconds.

### Progress

While `POST /api/unity/analysis` runs, `GET /api/unity/analysis/progress` returns:

| Field | Value |
| --- | --- |
| `stage` | The running stage, for example `unity` or `roslyn.load`. `null` between stages. |
| `elapsedSeconds` | The time since the work started. |
| `remainingSeconds` | The estimated time left. |
| `fraction` | The completed part, from 0 to 0.99. |

The estimate uses the last duration of each planned stage. The API keeps these durations in `Library/CodeGraphExtractor/stage-times.json`.
If a planned stage has no recorded duration, `remainingSeconds` and `fraction` are `null`. This occurs in the first analysis of a project.
If the running stage takes longer than its recorded duration, `remainingSeconds` is `null`.
When no analysis runs, the route returns 204.

`GET /api/unity/project` returns `changes` and `snapshot`.
`snapshot` gives the ID, creation time, git commit, and fingerprints of the published graphs.

### Git changes

`GET /api/unity/changes` finds the nodes that a commit, a commit range, or uncommitted work changed.
It uses git paths and one graph set. It does not run Unity or Roslyn.
It does not lock the project, so an analysis can start during the request.

Set `snapshotId` to the ID of the graph set on screen. Without `snapshotId`, the API uses the published set.
The API keeps the published set and the set that it replaced. It returns 409 for an older set.
It also returns 409 when a newer analysis deletes the set during the request.

| `source` | Files |
| --- | --- |
| `uncommitted` | Staged, unstaged, and untracked files. A staged edit counts when the work-tree file is the same as `HEAD` again. |
| `commit:<sha>` | The files of the commit. A merge commit gives the files changed from its first parent. |
| `since:<sha>` | The files changed after the commit, plus the uncommitted and untracked files. For a commit on another branch, the files changed after the branch point. |

`<sha>` can also be another git revision, for example `HEAD~3` or a branch name.
A renamed file gives two paths: the old path and the new path.
The API lists only files in `Assets/`, `Packages/`, and `ProjectSettings/`. The project can be in a subfolder of the repository.
Paths start at the project root, for example `Assets/Player.cs`.

The response contains these values:

| Field | Value |
| --- | --- |
| `commit` | The resolved commit. For `uncommitted`, the `HEAD` commit. |
| `snapshotId` | The graph set that the node IDs come from. |
| `paths` | All changed paths. |
| `assetNodes` | Asset GUIDs whose path changed. A `.meta` path matches the asset with the same path without `.meta`. A file in an embedded package folder matches the asset path `Packages/<package name>/`. |
| `codeNodes` | Code node IDs that have a declaration in a changed file. |
| `unmatchedPaths` | Changed paths that match no node, for example deleted or new files. |

When git ignores case (`core.ignorecase`), paths match without case. Then a case-only rename still matches its node.
A removed file matches its node until the next analysis removes the node. Then the file is an unmatched path.
To include new files in the graphs, run an analysis first.

`GET /api/unity/commits` gives the `sha`, `subject`, `author`, and `date` of each commit for a commit picker.
It lists only the commits that changed files in the project folder.

The API returns 400 for an unknown commit, `source`, or `snapshotId` format.
Both routes return 404 when the project is not in a git work tree or git is not installed.

### Publication and cancellation

Unity imports and source generators run project code.

A **generation** is the graph set from one successful analysis request.
The API publishes generations under `Library/CodeGraphExtractor/graphs/<run-id>/`.
A failed or canceled request keeps the previous published set.
A successful asset-only or code-only request invalidates the previous code-to-asset edges.
After publication, the API keeps the new and the replaced generation and removes older generations.
`GET /api/unity/diff` compares the two generations.
A request that reuses all graphs does not publish a generation.

Each download reads from the current generation.

Graph, project-information, and cleanup requests return 409 during extraction.
Downloads that already started can finish.
Run only one API instance for each project.

Cancellation depends on Editor ownership:

| State | Result of cancellation |
| --- | --- |
| Batch Editor started by the API | The API stops that Editor process. |
| Command queued in an open Editor | The API can withdraw the command. |
| Command accepted by an open Editor | The export finishes before the API discards unpublished output. The Editor stays open. |

The ten-minute command deadline applies only while the command waits in the queue.
An accepted export runs to completion.

### Remove the exporter and saved data

`DELETE /api/unity/project/data` deletes `Library/CodeGraphExtractor/`.
This folder contains the graphs, the snapshots, and the Editor bridge files.
The route also removes the Roslyn results that the API keeps in memory for the project.
It returns 204 when the folder does not exist.

`DELETE /api/unity/exporter` deletes `Packages/com.gamedev.asset-dependency-visualizer/`.
It deletes only a folder that the API installed:

| Exporter | Status | Next step |
| --- | --- | --- |
| Folder that the API installed | 204 | None. |
| Package that `Packages/manifest.json` declares | 409 | Remove the package in Unity Package Manager. |
| Symbolic link or junction | 409 | Remove the link manually. |
| No exporter | 404 | None. |

Both routes also return 409 in these conditions:

- An analysis of the project is in progress.
- The Unity Editor has the project open. Close the Editor, then send the request again.
- Another program locks a file in the folder.

After you delete the data, the next analysis runs Unity.
The next analysis that runs Unity installs a removed exporter again.

For example, run this PowerShell command:

```powershell
Invoke-RestMethod -Method Delete "http://127.0.0.1:5288/api/unity/project/data?projectPath=$([uri]::EscapeDataString($project))"
```

## Errors

Errors use problem-details JSON.
Read `title` for the error summary and `detail` for the cause.

| Status | Meaning |
| --- | --- |
| 400 | Invalid request or missing Editor. |
| 403 | Browser-origin restriction. |
| 404 | Missing graph, replaced generation, exporter, or no git work tree. |
| 409 | Project-state conflict. |
| 422 | Unity or extraction failed. Read `detail` and the named log file. |
| 500 | Unexpected server error. |

A 409 response identifies a busy project, unsaved changes, active Play Mode, or an Editor connection failure.
It can also indicate an initial package installation that requires Unity to close.
A request that reuses all graphs does not check the Editor for unsaved changes.
To check them, save the project or set `rebuild` to `true`.
For cleanup routes, it can indicate a declared or linked exporter, an open Editor, or a locked file.
An Editor-version mismatch returns 422.

## Configuration

Set values in `appsettings.json`, environment variables, or command-line arguments.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Urls` | `http://127.0.0.1:5288` | API listening address. |
| `AllowedHosts` | `localhost;127.0.0.1` | Allowed `Host` headers. |
| `Gui:AllowedOrigins` | `[]` | Allowed browser GUI origins. |
| `Unity:UseUnityHubLocations` | `true` | Search Unity Hub installation folders. |
| `Unity:EditorSearchDirectories` | `[]` | Additional folders that contain `<version>/Editor/Unity.exe`. |

To add an Editor location, append `-- --Unity:EditorSearchDirectories:0 "D:/Unity"` to the run command.
For a browser GUI on another port, append `-- --Gui:AllowedOrigins:0 "http://127.0.0.1:5173"`.

Same-origin browser clients and desktop clients use the default settings.
CORS controls which browser origins can read API responses.

Normal CI uses a fake Editor runner.
See [API and open-Editor checks](testing.md#api-and-open-editor-checks) for live Unity tests.
