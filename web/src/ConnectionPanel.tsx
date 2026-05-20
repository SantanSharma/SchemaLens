import { useState } from 'react';
import { getEngineInfo, normalizeBaseUrl, saveConnection, type ConnectionSettings } from './api';
import type { EngineInfo } from './types';

interface ConnectionPanelProps {
    initial: ConnectionSettings | null;
    onConnected: (conn: ConnectionSettings, engine: EngineInfo) => void;
}

export default function ConnectionPanel(props: ConnectionPanelProps) {
    const [baseUrl, setBaseUrl] = useState<string>(props.initial?.baseUrl ?? 'http://127.0.0.1:5101');
    const [token, setToken] = useState<string>(props.initial?.token ?? '');
    const [busy, setBusy] = useState<boolean>(false);
    const [error, setError] = useState<string | null>(null);

    async function handleVerify(): Promise<void> {
        const conn: ConnectionSettings = {
            baseUrl: normalizeBaseUrl(baseUrl),
            token: token.trim()
        };
        if (!conn.baseUrl || !conn.token) {
            setError('Base URL and bearer token are both required.');
            return;
        }
        setBusy(true);
        setError(null);
        try {
            const engine = await getEngineInfo(conn);
            saveConnection(conn);
            props.onConnected(conn, engine);
        } catch (e) {
            const message = e instanceof Error ? e.message : 'Unknown error';
            setError('Failed to verify connection: ' + message);
        } finally {
            setBusy(false);
        }
    }

    return (
        <div className='setup'>
            <div className='setup__hero'>
                <div className='setup__eyebrow'>Step 1 of 3</div>
                <h2 className='setup__title'>Connect to your SchemaLens API</h2>
                <p className='setup__subtitle'>
                    SchemaLens runs entirely on your machine. Start the API, paste the credentials it prints,
                    and we'll verify the link before moving on.
                </p>
            </div>
            <div className='setup__card'>
                <div className='setup__card-head'>
                    <span className='setup__card-step'>01</span>
                    <div>
                        <h3>API credentials</h3>
                        <p className='setup__hint'>
                            Copy <code>SCHEMALENS_URL</code> and <code>SCHEMALENS_TOKEN</code> from the terminal where you started the API.
                        </p>
                    </div>
                </div>
                <label className='setup__field'>
                    <span>Base URL</span>
                    <input
                        type='text'
                        value={baseUrl}
                        placeholder='http://127.0.0.1:5101'
                        onChange={(e) => setBaseUrl(e.target.value)}
                        disabled={busy}
                    />
                </label>
                <label className='setup__field'>
                    <span>Bearer token</span>
                    <input
                        type='password'
                        value={token}
                        placeholder='paste SCHEMALENS_TOKEN here'
                        onChange={(e) => setToken(e.target.value)}
                        disabled={busy}
                        autoComplete='off'
                    />
                </label>
                {error && <div className='setup__error'>{error}</div>}
                <div className='setup__actions'>
                    <button type='button' onClick={handleVerify} disabled={busy}>
                        {busy ? 'Verifying…' : 'Verify & Continue →'}
                    </button>
                </div>
            </div>
            <div className='setup__callout'>
                <div className='setup__callout-icon' aria-hidden='true'>🔒</div>
                <div>
                    <strong>Local-only by design.</strong>
                    <p>Kestrel binds to <code>127.0.0.1</code> — your token never leaves this machine.
                    It's stored in this browser tab's <code>sessionStorage</code> and cleared when you close it.</p>
                </div>
            </div>
        </div>
    );
}
