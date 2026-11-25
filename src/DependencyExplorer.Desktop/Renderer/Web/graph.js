/* Rendering only. Membership and dependency queries are supplied by the C# adapter. */
'use strict';
const cy = cytoscape({
  container: document.getElementById('graph'), elements: [], maxZoom: 3,
  style: [
    { selector: 'node', style: { 'label': 'data(label)', 'shape': 'roundrectangle', 'width': 145,
      'height': 48, 'background-color': '#718096', 'color': '#fff', 'font-size': 11,
      'text-valign': 'center', 'text-wrap': 'ellipsis', 'text-max-width': 130 } },
    { selector: 'node[category="selected"]', style: { 'background-color': '#265db3', 'border-width': 3, 'border-color': '#142d57' } },
    { selector: 'node[category="dependency"]', style: { 'background-color': '#26704c' } },
    { selector: 'node[category="dependent"]', style: { 'background-color': '#a75027' } },
    { selector: 'node[?changed]', style: { 'border-width': 4, 'border-style': 'double', 'border-color': '#d69e2e' } },
    { selector: 'edge', style: { 'curve-style': 'bezier', 'target-arrow-shape': 'triangle',
      'line-color': '#9aa9be', 'target-arrow-color': '#9aa9be', 'width': 1.5 } },
    { selector: 'edge[?isPotential]', style: {'line-style': 'dashed'} },
    { selector: 'edge[?relationship]', style: { 'label': 'data(relationship)', 'font-size': 9,
      'text-background-color': '#fff', 'text-background-opacity': 0.85, 'text-background-padding': 2 } }
  ]
});
let displayedDataset;
window.renderGraph = function (data) {
  if (data.nodes.length > 60 || data.edges.length > 180) throw new Error('Focused graph limits exceeded');
  // Ignore ordering and omission counters: only visible content/selection warrants a new layout.
  const dataset = JSON.stringify([
    data.selectedNodeId,
    data.nodes.map(n => JSON.stringify([n.id, n.label, n.category])).sort(),
    data.edges.map(e => JSON.stringify([e.source, e.target, e.relationship, e.isPotential, e.codeFilePath, e.sites])).sort()]);
  if (dataset === displayedDataset) {
    // Only git change marks can differ. Keep the layout, zoom, and pan.
    data.nodes.forEach(n => cy.getElementById(n.id).data('changed', n.changed));
    return true;
  }
  cy.elements().remove();
  cy.add(data.nodes.map(n => ({ data: { id: n.id, label: n.label, category: n.category, changed: n.changed } })));
  cy.add(data.edges.map(data => ({ data })));
  document.getElementById('hint').hidden = data.nodes.length !== 0;
  if (data.nodes.length) cy.layout({ name: 'breadthfirst', directed: true, spacingFactor: 1.25,
    // The default cy.extent() depends on the previous zoom and makes small graphs stay spread out.
    boundingBox: { x1: 0, y1: 0, w: cy.width(), h: cy.height() },
    fit: false, avoidOverlap: true, animate: false,
    stop: () => window.fitGraph() }).run();
  displayedDataset = dataset;
  return true;
};
window.fitGraph = () => cy.fit(cy.elements(), 35);
cy.on('tap', 'node', e => {
  if (typeof window.invokeCSharpAction === 'function')
    window.invokeCSharpAction(JSON.stringify({ type: 'nodeSelected', id: e.target.id() }));
});
cy.on('tap', 'edge', e => {
  if (typeof window.invokeCSharpAction === 'function')
    window.invokeCSharpAction(JSON.stringify({ type: 'edgeSelected', id: e.target.data() }));
});
new ResizeObserver(() => cy.resize()).observe(document.getElementById('graph'));
