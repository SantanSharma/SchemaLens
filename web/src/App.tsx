import { useEffect, useMemo, useState } from 'react';
import { DiffEditor } from '@monaco-editor/react';
import ConnectionPanel from './ConnectionPanel';
import ComparePanel from './ComparePanel';
import ImpactGraph from './ImpactGraph';
import {
    clearConnection,
    downloadDiagnostics,
    downloadJson,
    downloadReport,
    downloadScript,
    loadConnection,
    triggerBrowserDownload,
    type ConnectionSettings
} from './api';
import type {
    ChangeAction,
    ChangeItem,
    CompareResult,
    CompareResultEnvelope,
    EngineInfo,
    RiskLevel
} from './types';

type WorkflowStage = 'connect' | 'compare' | 'results';
type CenterView = 'diff' | 'graph';
type RiskFilter = 'All' | RiskLevel;
type ActionFilter = 'All' | 'Add' | 'Drop' | 'Alter';

const actionBadgeClass: Record<ChangeAction, string> = {
    Add: 'badge badge--add',
    Drop: 'badge badge--drop',
    Alter: 'badge badge--alter',
    Rename: 'badge badge--rename',
    NoOp: 'badge badge--noop'
};

const RISK_FILTERS: RiskFilter[] = ['All', 'Critical', 'High', 'Medium', 'Low'];
const ACTION_FILTERS: ActionFilter[] = ['All', 'Add', 'Drop', 'Alter'];

function ChangeList(props: {
    changes: ChangeItem[];
    totalChanges: number;
    selectedId: string | null;
    onSelect: (id: string) => void;
    search: string;
    onSearch: (value: string) => void;
    riskFilter: RiskFilter;
    onRiskFilter: (value: RiskFilter) => void;
    actionFilter: ActionFilter;
    onActionFilter: (value: ActionFilter) => void;
}) {
    return (
        <aside className='pane'>
            <div className='pane__header'>
                Changes ({props.changes.length}{props.changes.length !== props.totalChanges ? ' / ' + props.totalChanges : ''})
            </div>
            <div className='filters'>
                <input
                    type='search'
                    placeholder='Search by name or schema…'
                    value={props.search}
                    onChange={(e) => props.onSearch(e.target.value)}
                    className='filters__search'
                />
                <div className='filters__row' role='group' aria-label='Risk filter'>
                    {RISK_FILTERS.map((r) => (
                        <button
                            key={r}
                            type='button'
                            className={'chip' + (props.riskFilter === r ? ' is-active' : '')}
                            onClick={() => props.onRiskFilter(r)}
                        >
                            {r}
                        </button>
                    ))}
                </div>
                <div className='filters__row' role='group' aria-label='Action filter'>
                    {ACTION_FILTERS.map((a) => (
                        <button
                            key={a}
                            type='button'
                            className={'chip' + (props.actionFilter === a ? ' is-active' : '')}
                            onClick={() => props.onActionFilter(a)}
                        >
                            {a}
                        </button>
                    ))}
                </div>
            </div>
            {props.changes.length === 0 ? (
                <div className='empty'>
                    {props.totalChanges === 0
                        ? 'No differences detected between source and target.'
                        : 'No changes match the current filters.'}
                </div>
            ) : (
                <ul className='change-list'>
                    {props.changes.map((c) => (
                        <li
                            key={c.id}
                            className={'change-list__item change-list__item--risk-' + c.risk + (c.id === props.selectedId ? ' is-active' : '')}
                            onClick={() => props.onSelect(c.id)}
                        >
                            <span className={'risk-stripe risk-stripe--' + c.risk} aria-hidden='true' />
                            <div className='change-list__body'>
                                <div className='change-list__row'>
                                    <span className={'risk-dot risk-dot--' + c.risk} title={'Risk: ' + c.risk} />
                                    <strong className='change-list__name'>{c.schema}.{c.name}</strong>
                                    <span className={actionBadgeClass[c.action]}>{c.action}</span>
                                </div>
                                <div className='change-list__meta'>
                                    <span className='change-list__type'>{c.objectType}</span>
                                    {c.warnings && c.warnings.length > 0 && (
                                        <span className='change-list__warn'>⚠ {c.warnings.length}</span>
                                    )}
                                </div>
                            </div>
                        </li>
                    ))}
                </ul>
            )}
        </aside>
    );
}

function DiffPane(props: { change: ChangeItem | null; sourceLabel: string; targetLabel: string }) {
    if (!props.change) {
        return (
            <section className='diff-pane'>
                <div className='diff-pane__title'>No object selected</div>
                <div className='empty'>Select a change on the left to see the T-SQL diff.</div>
            </section>
        );
    }
    return (
        <section className={'diff-pane diff-pane--' + props.change.action.toLowerCase()}>
            <div className='diff-pane__title'>
                <span className='diff-pane__obj'>
                    <span className='diff-pane__schema'>{props.change.schema}.</span>{props.change.name}
                </span>
                <span className='diff-pane__divider' aria-hidden='true' />
                <span className='diff-pane__labels'>
                    <span className='diff-pane__chip diff-pane__chip--src'>{props.sourceLabel}</span>
                    <span className='diff-pane__chip-arrow'>→</span>
                    <span className='diff-pane__chip diff-pane__chip--tgt'>{props.targetLabel}</span>
                </span>
            </div>
            <div className='diff-pane__editor'>
                <DiffEditor
                    height='100%'
                    language='sql'
                    theme='vs-dark'
                    original={props.change.sourceSql || '-- (object does not exist in source)'}
                    modified={props.change.targetSql || '-- (object does not exist in target)'}
                    options={{
                        readOnly: true,
                        renderSideBySide: true,
                        renderOverviewRuler: true,
                        ignoreTrimWhitespace: false,
                        renderIndicators: true,
                        diffWordWrap: 'off',
                        minimap: { enabled: false },
                        fontSize: 12,
                        scrollBeyondLastLine: false,
                        renderLineHighlight: 'none'
                    }}
                />
            </div>
        </section>
    );
}

function DetailsPane(props: { change: ChangeItem | null }) {
    if (!props.change) {
        return (
            <aside className='pane'>
                <div className='pane__header'>Details</div>
                <div className='empty'>Nothing selected.</div>
            </aside>
        );
    }
    const c = props.change;
    return (
        <aside className='pane pane--details'>
            <div className={'pane__header pane__header--' + c.risk}>Details</div>
            <div className='details'>
                <div className='details__hero'>
                    <div className='details__title'>
                        <span className='details__schema'>{c.schema}.</span>
                        <span className='details__name'>{c.name}</span>
                    </div>
                    <div className='details__chips'>
                        <span className={actionBadgeClass[c.action]}>{c.action}</span>
                        <span className='summary-chip'>{c.objectType}</span>
                        <span className={'risk-chip risk-chip--' + c.risk}>
                            <span className={'risk-dot risk-dot--' + c.risk} />
                            {c.risk}
                        </span>
                    </div>
                </div>
                <p className='details__summary'>{c.summary}</p>
                {c.notes && c.notes.length > 0 && (
                    <div className='details__notes'>
                        <h3>Notes</h3>
                        <ul>
                            {c.notes.map((n, i) => (
                                <li key={i}>{n}</li>
                            ))}
                        </ul>
                    </div>
                )}
                {c.warnings && c.warnings.length > 0 && (
                    <div className='details__warnings'>
                        <h3>Warnings <span className='details__warn-count'>{c.warnings.length}</span></h3>
                        <ul>
                            {c.warnings.map((w, i) => (
                                <li key={i} className={'warn-item warn-item--' + w.severity.toLowerCase()}>
                                    <div className='warn-item__head'>
                                        {w.code && <span className='code-pill'>{w.code}</span>}
                                        <span className={'warn-item__severity warn-item__severity--' + w.severity.toLowerCase()}>{w.severity}</span>
                                    </div>
                                    <div className='warn-item__msg'>{w.message}</div>
                                </li>
                            ))}
                        </ul>
                    </div>
                )}
            </div>
        </aside>
    );
}

function riskCount(label: string, value: number, level: RiskLevel) {
    return (
        <span className='risk-stat'>
            <span className={'risk-dot risk-dot--' + level} />
            <span className='risk-stat__label'>{label}</span>
            <span className='risk-stat__value'>{value}</span>
        </span>
    );
}

function RiskBar(props: { low: number; medium: number; high: number; critical: number }) {
    const total = props.low + props.medium + props.high + props.critical;
    if (total === 0) return null;
    const pct = (n: number) => (n / total) * 100;
    return (
        <div className='risk-bar' title={`Risk distribution — ${total} change(s)`}>
            {props.critical > 0 && <span className='risk-bar__seg risk-bar__seg--Critical' style={{ width: pct(props.critical) + '%' }} />}
            {props.high > 0 && <span className='risk-bar__seg risk-bar__seg--High' style={{ width: pct(props.high) + '%' }} />}
            {props.medium > 0 && <span className='risk-bar__seg risk-bar__seg--Medium' style={{ width: pct(props.medium) + '%' }} />}
            {props.low > 0 && <span className='risk-bar__seg risk-bar__seg--Low' style={{ width: pct(props.low) + '%' }} />}
        </div>
    );
}

function BrandMark() {
    return (
        <svg className='brand__mark' viewBox='0 0 28 28' aria-hidden='true'>
            <defs>
                <linearGradient id='slGrad' x1='0' y1='0' x2='1' y2='1'>
                    <stop offset='0%' stopColor='#7c93ff' />
                    <stop offset='100%' stopColor='#2f81f7' />
                </linearGradient>
            </defs>
            <rect x='2' y='2' width='24' height='24' rx='7' fill='url(#slGrad)' />
            <path d='M9 9 L19 9 L19 13 L13 13 L13 15 L19 15 L19 19 L9 19 L9 15 L15 15 L15 13 L9 13 Z' fill='#0d1117' />
        </svg>
    );
}

export default function App() {
    const [connection, setConnection] = useState<ConnectionSettings | null>(null);
    const [engine, setEngine] = useState<EngineInfo | null>(null);
    const [result, setResult] = useState<CompareResult | null>(null);
    const [sessionId, setSessionId] = useState<string | null>(null);
    const [sourceLabel, setSourceLabel] = useState<string>('source');
    const [targetLabel, setTargetLabel] = useState<string>('target');
    const [selectedId, setSelectedId] = useState<string | null>(null);
    const [stage, setStage] = useState<WorkflowStage>('connect');
    const [centerView, setCenterView] = useState<CenterView>('diff');
    const [search, setSearch] = useState<string>('');
    const [riskFilter, setRiskFilter] = useState<RiskFilter>('All');
    const [actionFilter, setActionFilter] = useState<ActionFilter>('All');
    const [downloadError, setDownloadError] = useState<string | null>(null);
    const [downloading, setDownloading] = useState<string | null>(null);

    useEffect(() => {
        const existing = loadConnection();
        if (existing) {
            setConnection(existing);
        }
    }, []);

    const filteredChanges = useMemo<ChangeItem[]>(() => {
        if (!result) return [];
        const needle = search.trim().toLowerCase();
        return result.changes.filter((c) => {
            if (riskFilter !== 'All' && c.risk !== riskFilter) return false;
            if (actionFilter !== 'All' && c.action !== actionFilter) return false;
            if (needle) {
                const haystack = (c.schema + '.' + c.name + ' ' + c.summary).toLowerCase();
                if (!haystack.includes(needle)) return false;
            }
            return true;
        });
    }, [result, search, riskFilter, actionFilter]);

    const selected = useMemo<ChangeItem | null>(() => {
        if (!result || !selectedId) return null;
        return result.changes.find((c) => c.id === selectedId) ?? null;
    }, [result, selectedId]);

    function handleConnected(conn: ConnectionSettings, info: EngineInfo): void {
        setConnection(conn);
        setEngine(info);
        setStage('compare');
    }

    function handleResult(envelope: CompareResultEnvelope, _profile: string): void {
        setResult(envelope.result);
        setSessionId(envelope.sessionId);
        setSourceLabel(envelope.sourceLabel);
        setTargetLabel(envelope.targetLabel);
        setEngine(envelope.result.engine);
        setSelectedId(envelope.result.changes[0]?.id ?? null);
        setSearch('');
        setRiskFilter('All');
        setActionFilter('All');
        setDownloadError(null);
        setStage('results');
    }

    function handleDisconnect(): void {
        clearConnection();
        setConnection(null);
        setEngine(null);
        setResult(null);
        setSessionId(null);
        setSelectedId(null);
        setStage('connect');
    }

    function handleNewCompare(): void {
        setResult(null);
        setSessionId(null);
        setSelectedId(null);
        setDownloadError(null);
        setStage('compare');
    }

    async function handleDownload(kind: 'report' | 'script' | 'json' | 'diagnostics'): Promise<void> {
        if (!connection || !sessionId) return;
        setDownloadError(null);
        setDownloading(kind);
        try {
            let blob: Blob;
            let filename: string;
            switch (kind) {
                case 'report':
                    blob = await downloadReport(connection, sessionId);
                    filename = 'schemalens-report.html';
                    break;
                case 'script':
                    blob = await downloadScript(connection, sessionId);
                    filename = 'schemalens-deploy.sql';
                    break;
                case 'json':
                    blob = await downloadJson(connection, sessionId);
                    filename = 'schemalens-result.json';
                    break;
                case 'diagnostics':
                    blob = await downloadDiagnostics(connection, sessionId);
                    filename = 'schemalens-diagnostics.zip';
                    break;
            }
            triggerBrowserDownload(blob, filename);
        } catch (e) {
            const message = e instanceof Error ? e.message : 'Unknown error';
            setDownloadError('Download failed: ' + message);
        } finally {
            setDownloading(null);
        }
    }

    return (
        <div className='cockpit'>
            <header className='cockpit__header'>
                <div className='brand'>
                    <BrandMark />
                    <div className='brand__text'>
                        <h1>SchemaLens</h1>
                        {engine && <span className='brand__version'>{engine.name} · v{engine.version}</span>}
                    </div>
                </div>
                <nav className='stepper' aria-label='Workflow'>
                    <span className={'stepper__item' + (stage === 'connect' ? ' is-current' : (connection ? ' is-done' : ''))}>
                        <span className='stepper__num'>1</span>
                        <span className='stepper__label'>Connect</span>
                    </span>
                    <span className='stepper__sep' aria-hidden='true' />
                    <span className={'stepper__item' + (stage === 'compare' ? ' is-current' : (result ? ' is-done' : (connection ? '' : ' is-disabled')))}>
                        <span className='stepper__num'>2</span>
                        <span className='stepper__label'>Compare</span>
                    </span>
                    <span className='stepper__sep' aria-hidden='true' />
                    <span className={'stepper__item' + (stage === 'results' ? ' is-current' : (result ? ' is-done' : ' is-disabled'))}>
                        <span className='stepper__num'>3</span>
                        <span className='stepper__label'>Review</span>
                    </span>
                </nav>
                {stage === 'results' && (
                    <div className='endpoint-route'>
                        <span className='endpoint-pill endpoint-pill--source' title={'Source: ' + sourceLabel}>
                            <span className='endpoint-pill__label'>SOURCE</span>
                            <span className='endpoint-pill__value'>{sourceLabel}</span>
                        </span>
                        <span className='endpoint-route__arrow' aria-hidden='true'>→</span>
                        <span className='endpoint-pill endpoint-pill--target' title={'Target: ' + targetLabel}>
                            <span className='endpoint-pill__label'>TARGET</span>
                            <span className='endpoint-pill__value'>{targetLabel}</span>
                        </span>
                    </div>
                )}
                <div className='cockpit__header-spacer' />
                {stage === 'results' && (
                    <div className='view-toggle' role='group' aria-label='Center view'>
                        <button
                            type='button'
                            className={'view-toggle__btn' + (centerView === 'diff' ? ' is-active' : '')}
                            onClick={() => setCenterView('diff')}
                        >
                            Diff
                        </button>
                        <button
                            type='button'
                            className={'view-toggle__btn' + (centerView === 'graph' ? ' is-active' : '')}
                            onClick={() => setCenterView('graph')}
                        >
                            Graph
                        </button>
                    </div>
                )}
                {stage === 'results' && sessionId && (
                    <div className='downloads' role='group' aria-label='Downloads'>
                        <span className='downloads__label'>Export</span>
                        <button type='button' className='ghost-button' disabled={downloading !== null} onClick={() => handleDownload('report')} title='Download HTML report'>
                            {downloading === 'report' ? '…' : 'Report'}
                        </button>
                        <button type='button' className='ghost-button' disabled={downloading !== null} onClick={() => handleDownload('script')} title='Download T-SQL deploy script'>
                            {downloading === 'script' ? '…' : 'Script'}
                        </button>
                        <button type='button' className='ghost-button' disabled={downloading !== null} onClick={() => handleDownload('json')} title='Download JSON result'>
                            {downloading === 'json' ? '…' : 'JSON'}
                        </button>
                        <button type='button' className='ghost-button' disabled={downloading !== null} onClick={() => handleDownload('diagnostics')} title='Download diagnostics ZIP'>
                            {downloading === 'diagnostics' ? '…' : 'Diagnostics'}
                        </button>
                    </div>
                )}
                {stage === 'results' && (
                    <button type='button' className='primary-button primary-button--sm' onClick={handleNewCompare}>
                        + New compare
                    </button>
                )}
                {connection && (
                    <button type='button' className='ghost-button ghost-button--danger' onClick={handleDisconnect} title='Clear token from this tab'>
                        Disconnect
                    </button>
                )}
            </header>
            {downloadError && (
                <div className='cockpit__banner cockpit__banner--error'>{downloadError}</div>
            )}
            <div className='cockpit__body'>
                {stage === 'connect' && (
                    <ConnectionPanel initial={connection} onConnected={handleConnected} />
                )}
                {stage === 'compare' && connection && (
                    <ComparePanel connection={connection} onResult={handleResult} />
                )}
                {stage === 'results' && result && (
                    <>
                        <ChangeList
                            changes={filteredChanges}
                            totalChanges={result.changes.length}
                            selectedId={selectedId}
                            onSelect={setSelectedId}
                            search={search}
                            onSearch={setSearch}
                            riskFilter={riskFilter}
                            onRiskFilter={setRiskFilter}
                            actionFilter={actionFilter}
                            onActionFilter={setActionFilter}
                        />
                        {centerView === 'diff' ? (
                            <DiffPane change={selected} sourceLabel={sourceLabel} targetLabel={targetLabel} />
                        ) : (
                            <ImpactGraph
                                changes={filteredChanges}
                                selectedId={selectedId}
                                onSelect={setSelectedId}
                            />
                        )}
                        <DetailsPane change={selected} />
                    </>
                )}
            </div>
            <footer className='cockpit__footer'>
                {result ? (
                    <>
                        <span className='footer__total'>
                            <strong>{result.summary.total}</strong>
                            <span>change{result.summary.total === 1 ? '' : 's'}</span>
                        </span>
                        <span className='footer__sep' />
                        <span className='action-stat action-stat--add'>+{result.summary.add} added</span>
                        <span className='action-stat action-stat--drop'>−{result.summary.drop} dropped</span>
                        <span className='action-stat action-stat--alter'>~{result.summary.alter} altered</span>
                        <span className='footer__sep' />
                        <RiskBar low={result.summary.riskLow} medium={result.summary.riskMedium} high={result.summary.riskHigh} critical={result.summary.riskCritical} />
                        {riskCount('Critical', result.summary.riskCritical, 'Critical')}
                        {riskCount('High', result.summary.riskHigh, 'High')}
                        {riskCount('Medium', result.summary.riskMedium, 'Medium')}
                        {riskCount('Low', result.summary.riskLow, 'Low')}
                        {result.warnings.length > 0 && (
                            <span className='footer__warnings'>{result.warnings.length} warning{result.warnings.length === 1 ? '' : 's'}</span>
                        )}
                        <span className='cockpit__header-spacer' />
                        {connection && <span className='footer__endpoint'>{connection.baseUrl}</span>}
                    </>
                ) : (
                    <>
                        <span className='footer__hint'>
                            {stage === 'connect' && 'Step 1 · Authenticate with your local SchemaLens API to begin.'}
                            {stage === 'compare' && 'Step 2 · Choose a baseline and a candidate .dacpac to compare.'}
                        </span>
                        <span className='cockpit__header-spacer' />
                        {connection && <span className='footer__endpoint'>{connection.baseUrl}</span>}
                    </>
                )}
            </footer>
        </div>
    );
}
