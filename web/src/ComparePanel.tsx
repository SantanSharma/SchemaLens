import { useState } from 'react';
import { compareUpload, type ConnectionSettings } from './api';
import type { CompareResultEnvelope } from './types';

interface ComparePanelProps {
    connection: ConnectionSettings;
    onResult: (envelope: CompareResultEnvelope, profile: string) => void;
}

const PROFILES = ['Custom', 'Safe Review', 'Drift Audit', 'Deployment Prep'] as const;

export default function ComparePanel(props: ComparePanelProps) {
    const [sourceFile, setSourceFile] = useState<File | null>(null);
    const [targetFile, setTargetFile] = useState<File | null>(null);
    const [profile, setProfile] = useState<string>('Custom');
    const [busy, setBusy] = useState<boolean>(false);
    const [error, setError] = useState<string | null>(null);

    async function handleCompare(): Promise<void> {
        if (!sourceFile || !targetFile) {
            setError('Both source and target dacpac files are required.');
            return;
        }
        setBusy(true);
        setError(null);
        try {
            const envelope = await compareUpload(props.connection, sourceFile, targetFile);
            props.onResult(envelope, profile);
        } catch (e) {
            const message = e instanceof Error ? e.message : 'Unknown error';
            setError('Compare failed: ' + message);
        } finally {
            setBusy(false);
        }
    }

    return (
        <div className='setup'>
            <div className='setup__hero'>
                <div className='setup__eyebrow'>Step 2 of 3</div>
                <h2 className='setup__title'>Pick two dacpacs to compare</h2>
                <p className='setup__subtitle'>
                    Source is your baseline (what's deployed today). Target is the candidate you want to ship.
                    SchemaLens will produce a normalized diff, a risk-scored change list, and a deploy script.
                </p>
            </div>
            <div className='setup__card'>
                <div className='setup__card-head'>
                    <span className='setup__card-step'>02</span>
                    <div>
                        <h3>Dacpac selection</h3>
                        <p className='setup__hint'>
                            Both files stay on your machine — they're streamed straight into the local API.
                        </p>
                    </div>
                </div>
                <div className='dropzone-grid'>
                    <label className={'dropzone' + (sourceFile ? ' is-filled' : '') + (busy ? ' is-disabled' : '')}>
                        <span className='dropzone__role dropzone__role--source'>SOURCE · baseline</span>
                        <div className='dropzone__body'>
                            {sourceFile ? (
                                <>
                                    <span className='dropzone__filename'>{sourceFile.name}</span>
                                    <span className='dropzone__size'>{formatBytes(sourceFile.size)}</span>
                                </>
                            ) : (
                                <>
                                    <span className='dropzone__icon' aria-hidden='true'>↑</span>
                                    <span className='dropzone__hint'>Click to choose a .dacpac</span>
                                </>
                            )}
                        </div>
                        <input
                            type='file'
                            accept='.dacpac'
                            onChange={(e) => setSourceFile(e.target.files?.[0] ?? null)}
                            disabled={busy}
                        />
                    </label>
                    <span className='dropzone-grid__arrow' aria-hidden='true'>→</span>
                    <label className={'dropzone' + (targetFile ? ' is-filled' : '') + (busy ? ' is-disabled' : '')}>
                        <span className='dropzone__role dropzone__role--target'>TARGET · candidate</span>
                        <div className='dropzone__body'>
                            {targetFile ? (
                                <>
                                    <span className='dropzone__filename'>{targetFile.name}</span>
                                    <span className='dropzone__size'>{formatBytes(targetFile.size)}</span>
                                </>
                            ) : (
                                <>
                                    <span className='dropzone__icon' aria-hidden='true'>↑</span>
                                    <span className='dropzone__hint'>Click to choose a .dacpac</span>
                                </>
                            )}
                        </div>
                        <input
                            type='file'
                            accept='.dacpac'
                            onChange={(e) => setTargetFile(e.target.files?.[0] ?? null)}
                            disabled={busy}
                        />
                    </label>
                </div>
                <label className='setup__field'>
                    <span>Profile <em className='setup__field-note'>· informational only — engine options not yet wired</em></span>
                    <select
                        value={profile}
                        onChange={(e) => setProfile(e.target.value)}
                        disabled={busy}
                    >
                        {PROFILES.map((p) => (
                            <option key={p} value={p}>{p}</option>
                        ))}
                    </select>
                </label>
                {error && <div className='setup__error'>{error}</div>}
                <div className='setup__actions'>
                    <button type='button' onClick={handleCompare} disabled={busy || !sourceFile || !targetFile}>
                        {busy ? 'Comparing…' : 'Run Compare →'}
                    </button>
                </div>
            </div>
        </div>
    );
}

function formatBytes(bytes: number): string {
    if (bytes < 1024) return bytes + ' B';
    if (bytes < 1024 * 1024) return (bytes / 1024).toFixed(1) + ' KB';
    return (bytes / (1024 * 1024)).toFixed(2) + ' MB';
}
