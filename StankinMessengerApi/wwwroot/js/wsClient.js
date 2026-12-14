import { getToken } from './auth.js';

/**
 * WebSocket-клиент с JWT-аутентификацией, автопереподключением и heartbeat.
 * Используется для мгновенного обновления чатов, прочтений, реакций и WebRTC-сигналинга.
 */
export class WsClient {
    constructor() {
        this.ws = null;
        this.handlers = new Map();
        this.reconnectDelay = 1000;
        this.shouldReconnect = false;
        this.pingTimer = null;
        this.reconnectTimer = null;
        this.connectionId = null;
        this.isConnected = false;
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

    connect() {
        const token = getToken();
        if (!token) return;

        this.shouldReconnect = true;
        this._openSocket();
    }

    _openSocket() {
        const token = getToken();
        if (!token || !this.shouldReconnect) return;

        const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
        const url = `${proto}//${location.host}/ws?access_token=${encodeURIComponent(token)}`;

        try {
            this.ws = new WebSocket(url);
        } catch (err) {
            this._scheduleReconnect();
            return;
        }

        this.ws.addEventListener('open', () => {
            this.isConnected = true;
            this.reconnectDelay = 1000;
            this.emit('open', {});

            clearInterval(this.pingTimer);
            this.pingTimer = setInterval(() => {
                this.send({ type: 'ping' });
            }, 25000);
        });

        this.ws.addEventListener('message', (event) => {
            let msg;
            try { msg = JSON.parse(event.data); } catch { return; }
            if (msg.type === 'ws:connected') {
                this.connectionId = msg.connectionId;
            }
            this.emit(msg.type, msg);
            this.emit('*', msg);
        });

        this.ws.addEventListener('close', (ev) => {
            this.isConnected = false;
            clearInterval(this.pingTimer);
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
        clearTimeout(this.reconnectTimer);
        if (this.ws) {
            try { this.ws.close(); } catch {}
            this.ws = null;
        }
    }
}
