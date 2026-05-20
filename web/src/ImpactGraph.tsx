import { useMemo, useCallback } from 'react';
import ReactFlow, {
    Background,
    Controls,
    MiniMap,
    type Edge,
    type Node,
    type NodeMouseHandler
} from 'reactflow';
import 'reactflow/dist/style.css';
import type { ChangeItem, RiskLevel } from './types';

interface ImpactGraphProps {
    changes: ChangeItem[];
    selectedId: string | null;
    onSelect: (id: string) => void;
}

const RISK_COLOR: Record<RiskLevel, string> = {
    Low: '#3fb950',
    Medium: '#d29922',
    High: '#f85149',
    Critical: '#db61a2'
};

/**
 * A blast-radius visualization of the compare result. Groups changes by
 * <c>objectType</c> on the Y axis and lays them out left-to-right within
 * each row. Nodes are color-coded by risk so the eye lands on the highest
 * risk objects first. Edges link siblings inside the same schema to give a
 * cheap visual hint of related changes (full DacFx dependency edges are a
 * Phase 6 follow-up).
 */
export default function ImpactGraph(props: ImpactGraphProps) {
    const { changes, selectedId, onSelect } = props;

    const { nodes, edges } = useMemo(() => buildGraph(changes, selectedId), [changes, selectedId]);

    const handleNodeClick = useCallback<NodeMouseHandler>(
        (_event, node) => {
            onSelect(node.id);
        },
        [onSelect]
    );

    if (changes.length === 0) {
        return (
            <section className='diff-pane'>
                <div className='diff-pane__title'>Impact graph</div>
                <div className='empty'>No differences to visualize.</div>
            </section>
        );
    }

    return (
        <section className='diff-pane'>
            <div className='diff-pane__title'>Impact graph &mdash; {changes.length} change(s)</div>
            <div className='diff-pane__editor' style={{ gridTemplateColumns: '1fr', background: '#0d1117' }}>
                <ReactFlow
                    nodes={nodes}
                    edges={edges}
                    onNodeClick={handleNodeClick}
                    fitView
                    proOptions={{ hideAttribution: true }}
                    nodesDraggable={false}
                    nodesConnectable={false}
                    elementsSelectable={true}
                >
                    <Background color='#30363d' gap={20} />
                    <MiniMap
                        pannable
                        zoomable
                        style={{ background: '#161b22' }}
                        nodeColor={(n) => (n.data?.risk ? RISK_COLOR[n.data.risk as RiskLevel] : '#8d96a0')}
                    />
                    <Controls showInteractive={false} />
                </ReactFlow>
            </div>
        </section>
    );
}

interface GraphData {
    nodes: Node[];
    edges: Edge[];
}

function buildGraph(changes: ChangeItem[], selectedId: string | null): GraphData {
    const groups = new Map<string, ChangeItem[]>();
    for (const change of changes) {
        const key = change.objectType;
        const list = groups.get(key) ?? [];
        list.push(change);
        groups.set(key, list);
    }

    const orderedTypes = Array.from(groups.keys()).sort();
    const rowHeight = 90;
    const colWidth = 220;

    const nodes: Node[] = [];
    orderedTypes.forEach((type, rowIndex) => {
        const items = groups.get(type) ?? [];
        items.forEach((change, colIndex) => {
            const color = RISK_COLOR[change.risk];
            const isSelected = change.id === selectedId;
            nodes.push({
                id: change.id,
                position: { x: colIndex * colWidth, y: rowIndex * rowHeight },
                data: {
                    label: (
                        <div style={{ textAlign: 'left', fontFamily: 'inherit' }}>
                            <div style={{ fontWeight: 600, fontSize: 11, color: '#e6edf3' }}>
                                [{change.schema}].[{change.name}]
                            </div>
                            <div style={{ fontSize: 10, color: '#8d96a0', marginTop: 2 }}>
                                {change.action} · {change.objectType}
                            </div>
                        </div>
                    ),
                    risk: change.risk
                },
                style: {
                    background: '#1f2630',
                    border: `2px solid ${color}`,
                    borderRadius: 6,
                    padding: '6px 10px',
                    color: '#e6edf3',
                    width: 200,
                    boxShadow: isSelected ? `0 0 0 3px ${color}66` : 'none'
                }
            });
        });
    });

    // Cheap visual edges: connect siblings within the same schema.
    const edges: Edge[] = [];
    const bySchema = new Map<string, ChangeItem[]>();
    for (const change of changes) {
        const list = bySchema.get(change.schema) ?? [];
        list.push(change);
        bySchema.set(change.schema, list);
    }
    for (const siblings of bySchema.values()) {
        for (let i = 1; i < siblings.length; i++) {
            const from = siblings[i - 1];
            const to = siblings[i];
            edges.push({
                id: from.id + '__' + to.id,
                source: from.id,
                target: to.id,
                style: { stroke: '#30363d', strokeWidth: 1 },
                animated: false
            });
        }
    }

    return { nodes, edges };
}
