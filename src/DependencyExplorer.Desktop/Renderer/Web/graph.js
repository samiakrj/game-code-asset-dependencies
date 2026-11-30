/* Rendering only. Membership and dependency queries are supplied by the C# adapter. */
'use strict';
// Colors come from the CSS variables of the active theme in graph.css.
const token = name => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
const graphStyle = () => [
  // A zero-width space before each capital and dot lets a long name wrap between words, not inside one.
  { selector: 'node', style: { 'label': n => n.data('label').replace(/([a-z0-9])(?=[A-Z.])/g, '$1\u200b'), 'shape': 'roundrectangle', 'width': 128,
    'height': 48, 'background-color': token('--node'), 'color': token('--node-text'), 'font-size': 13,
    'font-family': '"Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif', 'font-weight': 600, 'corner-radius': 8,
    'text-valign': 'center', 'text-wrap': 'wrap', 'text-overflow-wrap': 'whitespace', 'text-max-width': 116, 'line-height': 1.15 } },
  { selector: 'node[category="selected"]', style: { 'background-color': token('--selected'), 'border-width': 3, 'border-color': token('--selected-border') } },
  { selector: 'node[category="dependency"]', style: { 'background-color': token('--dependency') } },
  // A dashed border tells dependents apart without color.
  { selector: 'node[category="dependent"]', style: { 'background-color': token('--dependent'), 'border-width': 2,
    'border-style': 'dashed', 'border-color': token('--dependent-border') } },
  { selector: 'node[?changed]', style: { 'border-width': 4, 'border-style': 'double', 'border-color': token('--changed') } },
  { selector: 'edge', style: { 'curve-style': 'bezier', 'target-arrow-shape': 'triangle',
    'line-color': token('--edge'), 'target-arrow-color': token('--edge'), 'width': 1.5 } },
  { selector: 'edge[?isPotential]', style: {'line-style': 'dashed'} },
  { selector: 'edge[?relationship]', style: { 'label': 'data(relationship)', 'font-size': 12, 'color': token('--text'),
    'text-background-color': token('--background'), 'text-background-opacity': 0.85, 'text-background-padding': 2 } }
];
// Cytoscape scales cached label bitmaps with the zoom. Two or more canvas pixels per screen pixel keep the labels sharp.
const cy = cytoscape({ container: document.getElementById('graph'), elements: [], maxZoom: 3, style: graphStyle(),
  pixelRatio: Math.max(2, window.devicePixelRatio || 1) });
// Applies the light or dark theme. Keeps the elements, zoom, and pan.
window.setTheme = function (theme) {
  document.documentElement.dataset.theme = theme;
  cy.style(graphStyle());
  return true;
};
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
  if (data.nodes.length) cy.layout({ name: 'breadthfirst', directed: true, spacingFactor: 1.1,
    // The default cy.extent() depends on the previous zoom and makes small graphs stay spread out.
    // Node centers stay one node size plus the fit padding inside the canvas, so the fit needs no zoom out.
    boundingBox: { x1: 0, y1: 0, w: Math.max(1, cy.width() - 198), h: Math.max(1, cy.height() - 118) },
    fit: false, avoidOverlap: true, animate: false,
    stop: () => window.fitGraph() }).run();
  displayedDataset = dataset;
  return true;
};
// A small graph would fill the canvas at maximum zoom. Keep it at a readable size instead.
window.fitGraph = () => {
  cy.fit(cy.elements(), 35);
  if (cy.zoom() > 1) { cy.zoom(1); cy.center(); }
};
cy.on('tap', 'node', e => {
  if (typeof window.invokeCSharpAction === 'function')
    window.invokeCSharpAction(JSON.stringify({ type: 'nodeSelected', id: e.target.id() }));
});
cy.on('tap', 'edge', e => {
  if (typeof window.invokeCSharpAction === 'function')
    window.invokeCSharpAction(JSON.stringify({ type: 'edgeSelected', id: e.target.data() }));
});
// The application owns the shortcuts. Stop the browser ones (find, print, reload) and send the key to the application.
// Synthetic input can have no code, so the key name is the fallback.
document.addEventListener('keydown', e => {
  const code = e.code || e.key;
  if (!e.ctrlKey && !e.altKey && !/^(F\d+|Escape|BrowserBack|BrowserForward)$/.test(code)) return;
  e.preventDefault();
  if (typeof window.invokeCSharpAction === 'function')
    window.invokeCSharpAction(JSON.stringify({ type: 'key', code, ctrl: e.ctrlKey, alt: e.altKey, shift: e.shiftKey }));
});
// The mouse back and forward buttons step through the selected nodes. Send them as the browser keys of the same name.
document.addEventListener('mouseup', e => {
  if (e.button !== 3 && e.button !== 4) return;
  e.preventDefault();
  if (typeof window.invokeCSharpAction === 'function')
    window.invokeCSharpAction(JSON.stringify({ type: 'key', code: e.button === 3 ? 'BrowserBack' : 'BrowserForward', ctrl: false, alt: false, shift: false }));
});
// A display scale change resizes the page. Cytoscape reads its pixel ratio option only at start, so set the new one here.
new ResizeObserver(() => {
  cy.renderer().forcedPixelRatio = Math.max(2, window.devicePixelRatio || 1);
  cy.resize();
}).observe(document.getElementById('graph'));
