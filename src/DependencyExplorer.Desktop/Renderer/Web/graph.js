/* Rendering only. Membership and dependency queries are supplied by the C# adapter. */
'use strict';
const cy = cytoscape({
  container: document.getElementById('graph'), elements: [], minZoom: 0.12, maxZoom: 3,
  style: [
    { selector: 'node', style: { 'label': 'data(label)', 'shape': 'roundrectangle', 'width': 145,
      'height': 48, 'background-color': '#718096', 'color': '#fff', 'font-size': 11,
      'text-valign': 'center', 'text-wrap': 'ellipsis', 'text-max-width': 130 } },
    { selector: 'node[category="selected"]', style: { 'background-color': '#265db3', 'border-width': 3, 'border-color': '#142d57' } },
    { selector: 'node[category="dependency"]', style: { 'background-color': '#26704c' } },
    { selector: 'node[category="dependent"]', style: { 'background-color': '#a75027' } },
    { selector: 'edge', style: { 'curve-style': 'bezier', 'target-arrow-shape': 'triangle',
      'line-color': '#9aa9be', 'target-arrow-color': '#9aa9be', 'width': 1.5 } }
  ]
});
window.renderGraph = function (data) {
  if (data.nodes.length > 60 || data.edges.length > 180) throw new Error('Focused graph limits exceeded');
  cy.elements().remove();
  cy.add(data.nodes.map(n => ({ data: { id: n.id, label: n.label, category: n.category } })));
  cy.add(data.edges.map(e => ({ data: { source: e.source, target: e.target } })));
  document.getElementById('hint').hidden = data.nodes.length !== 0;
  if (data.nodes.length) cy.layout({ name: 'breadthfirst', directed: true, spacingFactor: 1.25,
    padding: 35, avoidOverlap: true, animate: false }).run();
  return true;
};
window.fitGraph = () => cy.fit(undefined, 35);
cy.on('tap', 'node', e => {
  if (typeof window.invokeCSharpAction === 'function')
    window.invokeCSharpAction(JSON.stringify({ type: 'nodeSelected', id: e.target.id() }));
});
new ResizeObserver(() => cy.resize()).observe(document.getElementById('graph'));
