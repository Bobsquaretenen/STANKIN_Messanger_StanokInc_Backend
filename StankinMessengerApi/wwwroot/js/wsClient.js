import { getToken } from './auth.js';

/**
 * WebSocket-клиент с JWT-аутентификацией, автопереподключением, heartbeat
 * и оценкой качества соединения:
 *   - 'good'    (зелёный) — стабильное соединение, низкая задержка
 *   - 'poor'    (жёлтый)  — высокая задержка (>= 350 мс), задержка ответа на ping или переподключение
 *   - 'offline' (красный) — нет подключения к интернету или сервер недоступен
 */
export class WsClient {
    constructor() {
        this.ws = null;
        this.handlers = new Map();
        this.reconnectDelay = 1000;
        this.shouldReconnect = false;
        this.pingTimer = null;
        this.pongTimeout = null;
        this.reconnectTimer = null;
        this.connectionId = null;
        this.isConnected = false;
        this.lastPingSentAt = 0;
        this.lastRttMs = null;
        this.missedAttempts = 0;
        this.quality = navigator.onLine ? 'poor' : 'offline';

        this._onOnline = () => {
            this.missedAttempts = 0;
            this._setQuality(this.isConnected ? 'good' : 'poor');
            if (this.shouldReconnect && !this.isConnected) {
                clearTimeout(this.reconnectTimer);
                this._openSocket();
            }
        };
        this._onOffline = () => {
            clearTimeout(this.pongTimeout);
            this._setQuality('offline');
        };
        window.addEventListener('online', this._onOnline);
        window.addEventListener('offline', this._onOffline);
    }

    on(eventType, callback) {
        if (!this.handlers.has(eventType)) this.handlers.set(eventType, new Set());
        this.handlers.get(eventType).add(callback);
        return () => this.handlers.get(eventType)?.delete(callback);
    }

    emit(eventType, data) {
        const set = this.handlers.get(eventType);
        if (!set) return;
        for (const fn of set) {
            try { fn(data); } catch (e) { console.error('WS handler error:', e); }
        }
    }

    _setQuality(state, rttMs = this.lastRttMs) {
        const prev = this.quality;
        this.quality = state;
        if (prev !== state || state === 'good' || state === 'poor') {
            this.emit('quality', { state, rttMs });
        }
    }

    _sendPing() {
        if (!navigator.onLine) {
            this._setQuality('offline');
            return;
        }
        if (!this.ws || this.ws.readyState !== WebSocket.OPEN) return;

        this.lastPingSentAt = performance.now();
        this.send({ type: 'ping' });

        clearTimeout(this.pongTimeout);
        this.pongTimeout = setTimeout(() => {
            if (!navigator.onLine) {
                this._setQuality('offline');
            } else {
                this._setQuality('poor', null);
            }
        }, 3500);
    }

    connect() {
        const token = getToken();
        if (!token) return;

        this.shouldReconnect = true;
        this._setQuality(navigator.onLine ? 'poor' : 'offline');
        this._openSocket();
    }

    _openSocket() {
        const token = getToken();
        if (!token || !this.shouldReconnect) return;

        if (!navigator.onLine) {
            this._setQuality('offline');
            this._scheduleReconnect();
            return;
        }

        const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
        const url = `${proto}//${location.host}/ws?access_token=${encodeURIComponent(token)}`;

        try {
            this.ws = new WebSocket(url);
        } catch {
            this.missedAttempts++;
            this._setQuality(this.missedAttempts >= 2 ? 'offline' : 'poor');
            this._scheduleReconnect();
            return;
        }

        this.ws.addEventListener('open', () => {
            this.isConnected = true;
            this.reconnectDelay = 1000;
            this.missedAttempts = 0;

            const connType = navigator.connection?.effectiveType;
            const slowLink = connType === '2g' || connType === 'slow-2g';
            this._setQuality(slowLink ? 'poor' : 'good', this.lastRttMs);
            this.emit('open', {});

            clearInterval(this.pingTimer);
            this._sendPing();
            this.pingTimer = setInterval(() => this._sendPing(), 8000);
        });

        this.ws.addEventListener('message', (event) => {
            let msg;
            try { msg = JSON.parse(event.data); } catch { return; }
            if (msg.type === 'ws:connected') {
                this.connectionId = msg.connectionId;
            } else if (msg.type === 'pong') {
                clearTimeout(this.pongTimeout);
                if (this.lastPingSentAt > 0) {
                    const rtt = Math.round(performance.now() - this.lastPingSentAt);
                    this.lastRttMs = rtt;
                    const connType = navigator.connection?.effectiveType;
                    const isSlow = rtt >= 350 || connType === '2g' || connType === 'slow-2g';
                    this._setQuality(isSlow ? 'poor' : 'good', rtt);
                }
                return;
            }
            this.emit(msg.type, msg);
            this.emit('*', msg);
        });

        this.ws.addEventListener('close', (ev) => {
            this.isConnected = false;
            clearInterval(this.pingTimer);
            clearTimeout(this.pongTimeout);
            this.missedAttempts++;

            if (!navigator.onLine || this.missedAttempts >= 2) {
                this._setQuality('offline', null);
            } else {
                this._setQuality('poor', null);
            }

            this.emit('close', ev);
            if (this.shouldReconnect) {
                this._scheduleReconnect();
            }
        });

        this.ws.addEventListener('error', () => {
            // close сработает следом
        });
    }

    _scheduleReconnect() {
        clearTimeout(this.reconnectTimer);
        this.reconnectTimer = setTimeout(() => {
            this.reconnectDelay = Math.min(this.reconnectDelay * 1.6, 10000);
            this._openSocket();
        }, this.reconnectDelay);
    }

    send(payload) {
        if (this.ws && this.ws.readyState === WebSocket.OPEN) {
            this.ws.send(JSON.stringify(payload));
            return true;
        }
        return false;
    }

    disconnect() {
        this.shouldReconnect = false;
        clearInterval(this.pingTimer);
        clearTimeout(this.pongTimeout);
        clearTimeout(this.reconnectTimer);
        window.removeEventListener('online', this._onOnline);
        window.removeEventListener('offline', this._onOffline);
        if (this.ws) {
            try { this.ws.close(); } catch {}
            this.ws = null;
        }
    }
}

/** Применяет состояние качества соединения к индикатору .ws-dot */
export function applyConnectionDot(dotEl, { state, rttMs } = {}) {
    if (!dotEl) return;
    dotEl.classList.remove('good', 'online', 'poor', 'offline');
    if (state === 'good') {
        dotEl.classList.add('good');
        dotEl.title = typeof rttMs === 'number'
            ? `Хорошее соединение (${rttMs} мс)`
            : 'Хорошее соединение';
    } else if (state === 'poor') {
        dotEl.classList.add('poor');
        dotEl.title = typeof rttMs === 'number'
            ? `Слабое соединение (${rttMs} мс)`
            : 'Слабое соединение / переподключение...';
    } else {
        dotEl.classList.add('offline');
        dotEl.title = 'Нет подключения к интернету';
    }
}
