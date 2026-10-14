# Code Graph Integration Testing

This folder contains the integration test used to validate the Code Graph extractor.

The test runs the extractor on a Unity project and compares the generated Code Graph against an expected graph.

It can be used in two ways:

- **Strict mode** for small controlled projects where the complete expected graph is known (the generated graph must match exactly the expected graph)
- **Non-strict mode** for large real-world Unity projects where only a selected set of dependencies is manually verified.

To run the test:

```powershell
.\tests\CodeGraphExtractor.Tests\Integration\run-code-graph-validation.ps1 `
  -ProjectPath "C:\path\to\UnityProject" `
  -ExpectedPath ".\tests\CodeGraphExpected\Game.json"
```

---

## How the test works

The validation process is:

```text
Unity Project
      ↓
Code Graph Extractor
      ↓
Generated Graph
      ↓
Compare with Expected Graph
      ↓
PASS / FAIL
```

The expected graph is stored as a JSON file under:

```text
tests/CodeGraphExpected/
```

The test compares the expected nodes, type-level dependencies, and file-level dependencies with the graph produced by the extractor.

It also checks for duplicate nodes and duplicate dependencies.

---

# Testing a Controlled Project

Run the test suite from the repository root:

```powershell
dotnet restore GraphEngine.slnx
dotnet build GraphEngine.slnx
dotnet test .\tests\CodeGraphExtractor.Tests\CodeGraphExtractor.Tests.csproj
```

These tests are intended to verify the complete expected graph and detect regressions, missing dependencies, unexpected dependencies, and duplicates.

---

# Testing a Real Unity Project

Real games should remain outside this repository.

Before running the validation, make sure:

```text
the correct Unity project root is used
the required Unity version is installed
the Unity project compiles successfully
the Code Graph compilation manifest exists
an expected JSON file has been created
```

The Unity project root must contain:

```text
Assets/
Packages/
ProjectSettings/
```

---

## Generate the Code Graph manifest

If the Unity compilation manifest has not been generated yet, run:

```powershell
dotnet run --project .\src\CodeGraph.Cli -- `
  --project "C:\path\to\UnityProject" `
  --output "C:\path\to\code-graph.json" `
  --unity-editor "C:\Program Files\Unity\Hub\Editor\<version>\Editor\Unity.exe"
```

The manifest should then exist under:

```text
<UnityProject>\Library\CodeGraphExtractor\
unity-compilation-manifest.unity-code-graph.json
```

Once the manifest exists, it can be reused for validation.

---

# Understanding the Result

Successful validation:

```text
VALIDATION PASSED
```

means that the generated graph satisfies the expected graph.

For non-strict validation, this means that all manually selected expected dependencies were found.

Failed validation:

```text
VALIDATION FAILED
```

means that at least one expected condition was not satisfied.

The failure message identifies what was missing or incorrect.

Example:

```text
Missing file edge:
Assets/.../StoreDownloaderTEST.cs
|
Assets/.../StorePath.cs
|
Calls
```

This means the expected `Calls` dependency between those two files was not found.

The generated graph is also written under:

```text
TestResults/CodeGraph/
```

and can be inspected when investigating a failure.