namespace GraphEngine.Code;

//Representation of an methode or call as a node
public class CodeNode : IGraphNode
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string QualifiedName { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public List<CodeDeclaration> Declarations { get; set; } = []; 
    public List<string> Dependencies { get; set; } = [];
    public List<string> Dependents { get; set; } = [];
}

public class CodeDeclaration
{
    public string FilePath { get; set; } = string.Empty;
    public int Line { get; set; }
}