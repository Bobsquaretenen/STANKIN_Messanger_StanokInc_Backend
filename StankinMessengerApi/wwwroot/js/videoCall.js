import { WsClient, applyConnectionDot } from './wsClient.js';
import { apiFetch } from './auth.js';

const ICE_SERVERS = [
  { urls: "stun:stun.relay.metered.ca:80" },
  { urls: "turn:global.relay.metered.ca:80", username: "a1bd896c70c1c0f28077382d", credential: "fIip4k85qk99J23C" },
  { urls: "turn:global.relay.metered.ca:80?transport=tcp", username: "a1bd896c70c1c0f28077382d", credential: "fIip4k85qk99J23C" },
  { urls: "turn:global.relay.metered.ca:443", username: "a1bd896c70c1c0f28077382d", credential: "fIip4k85qk99J23C" },
  { urls: "turns:global.relay.metered.ca:443?transport=tcp", username: "a1bd896c70c1c0f28077382d", credential: "fIip4k85qk99J23C" },
];

function getInitials(name) {
    const parts = String(name || '?').trim().split(/\s+/).filter(Boolean);
    if (parts.length >= 2) return (parts[0][0] + parts[1][0]).toUpperCase();
    return (parts[0] || '?').slice(0, 2).toUpperCase();
}

function showCallToast(message, type = 'info') {
    let container = document.getElementById('toast-container');
    if (!container) {
        container = document.createElement('div');
        container.id = 'toast-container';
        document.body.appendChild(container);
    }
    const toast = document.createElement('div');
    toast.className = `toast toast-${type}`;
    toast.textContent = message;
    container.appendChild(toast);
    setTimeout(() => {
        toast.classList.add('toast-hide');
        setTimeout(() => toast.remove(), 300);
    }, 3200);
}

/**
 * Менеджер групповых аудио- и видеозвонков на базе WebRTC (Mesh) + WebSocket сигналинга.
 */
export class VideoCallManager {
    constructor({ chatId, mode, user }) {
        this.chatId = chatId;
        this.mode = 'video';
        this.user = user;

        this.ws = new WsClient();
        this.localStream = null;
        this.screenStream = null;
        this.isMicOn = false;
        this.isCamOn = false;
        this.isScreenSharing = false;
        this.isSharePreviewVisible = false;
        this.joined = false;
        this.ended = false;

        /** Map<connectionId, { pc, peer, stream, pendingIce, tileEl, videoEl, audioEl, placeholderEl, micIconEl, screenIconEl }> */
        this.peers = new Map();

        this.gridEl = document.getElementById('participantsGrid');
        this.localVideo = document.getElementById('localVideo');
        this.localPlaceholder = document.getElementById('localPlaceholder');
        this.localStatusSub = document.getElementById('localStatusSub');
        this.localInitials = document.getElementById('localInitials');
        this.localDisplayName = document.getElementById('localDisplayName');
        this.micMutedIcon = document.getElementById('localMicMutedIcon');
        this.localScreenIcon = document.getElementById('localScreenIcon');

        this.micBtn = document.getElementById('toggleMicBtn');
        this.camBtn = document.getElementById('toggleCamBtn');
        this.shareBtn = document.getElementById('shareScreenBtn');
        this.toggleSharePreviewBtn = document.getElementById('toggleSharePreviewBtn');
        this.endBtn = document.getElementById('endCallBtn');

        this.screenShareOverlay = document.getElementById('screenShareOverlay');
        this.screenShareVideo = document.getElementById('screenShareVideo');
        this.fullscreenShareBtn = document.getElementById('fullscreenShareBtn');
        this.closeShareBannerBtn = document.getElementById('closeShareBannerBtn');
        this.wsDot = document.getElementById('wsCallDot');
        this.countLabel = document.getElementById('participantsCountLabel');
        this.activeFullscreenEl = null;

        const displayName = user.fullName || user.login || 'Вы';
        if (this.localInitials) this.localInitials.textContent = getInitials(displayName);
        if (this.localDisplayName) this.localDisplayName.textContent = `${displayName} (Вы)`;

        this.bindEvents();
        this.bindWebSocketEvents();
        this.updateUI();
    }

    bindEvents() {
        this.endBtn?.addEventListener('click', () => this.leaveCall(false));
        this.micBtn?.addEventListener('click', () => this.toggleMic());
        this.camBtn?.addEventListener('click', () => this.toggleCamera());
        this.shareBtn?.addEventListener('click', () => this.toggleScreenShare());
        this.toggleSharePreviewBtn?.addEventListener('click', () => {
            if (!this.isScreenSharing) return;
            this.setSharePreviewVisible(!this.isSharePreviewVisible);
        });

        this.fullscreenShareBtn?.addEventListener('click', (e) => {
            e.stopPropagation();
            if (this.screenShareOverlay) this.toggleElementFullscreen(this.screenShareOverlay);
        });

        this.screenShareVideo?.addEventListener('dblclick', () => {
            if (this.screenShareOverlay) this.toggleElementFullscreen(this.screenShareOverlay);
        });

        this.closeShareBannerBtn?.addEventListener('click', (e) => {
            e.stopPropagation();
            if (this.isElementFullscreen(this.screenShareOverlay)) {
                this.exitFullscreen();
            }
            this.setSharePreviewVisible(false);
        });

        document.addEventListener('fullscreenchange', () => this.syncFullscreenButtons());
        document.addEventListener('webkitfullscreenchange', () => this.syncFullscreenButtons());
        document.addEventListener('keydown', (e) => {
            if (e.key === 'Escape' && this.activeFullscreenEl) {
                this.exitFullscreen();
            }
        });

        document.getElementById('returnToChatBtn')?.addEventListener('click', () => this.redirectBack());
    }

    isElementFullscreen(el) {
        if (!el) return false;
        const nativeFs = document.fullscreenElement || document.webkitFullscreenElement;
        return nativeFs === el || el.classList.contains('is-fullscreen');
    }

    async toggleElementFullscreen(el) {
        if (!el) return;
        if (this.isElementFullscreen(el)) {
            await this.exitFullscreen();
            return;
        }
        if (this.activeFullscreenEl && this.activeFullscreenEl !== el) {
            this.activeFullscreenEl.classList.remove('is-fullscreen');
        }
        this.activeFullscreenEl = el;
        el.classList.add('is-fullscreen');
        try {
            if (el.requestFullscreen) await el.requestFullscreen();
            else if (el.webkitRequestFullscreen) el.webkitRequestFullscreen();
        } catch {
            // CSS-фоллбэк .is-fullscreen уже активен
        }
        this.syncFullscreenButtons();
    }

    async exitFullscreen() {
        const nativeFs = document.fullscreenElement || document.webkitFullscreenElement;
        if (nativeFs) {
            try {
                if (document.exitFullscreen) await document.exitFullscreen();
                else if (document.webkitExitFullscreen) document.webkitExitFullscreen();
            } catch {}
        }
        if (this.activeFullscreenEl) {
            this.activeFullscreenEl.classList.remove('is-fullscreen');
            this.activeFullscreenEl = null;
        }
        document.querySelectorAll('.is-fullscreen').forEach(el => el.classList.remove('is-fullscreen'));
        this.syncFullscreenButtons();
    }

    syncFullscreenButtons() {
        const nativeFs = document.fullscreenElement || document.webkitFullscreenElement;
        if (!nativeFs && this.activeFullscreenEl && !this.activeFullscreenEl.classList.contains('is-fullscreen')) {
            this.activeFullscreenEl = null;
        }

        if (this.fullscreenShareBtn && this.screenShareOverlay) {
            const isFs = this.isElementFullscreen(this.screenShareOverlay);
            this.fullscreenShareBtn.innerHTML = isFs
                ? '<i class="ph ph-arrows-in"></i><span>Свернуть</span>'
                : '<i class="ph ph-arrows-out"></i><span>На весь экран</span>';
            this.fullscreenShareBtn.title = isFs ? 'Выйти из полноэкранного режима' : 'Развернуть на весь экран';
        }

        for (const entry of this.peers.values()) {
            if (!entry.fsBtn) continue;
            const isFs = this.isElementFullscreen(entry.tileEl);
            entry.fsBtn.innerHTML = isFs
                ? '<i class="ph ph-arrows-in"></i><span>Свернуть</span>'
                : '<i class="ph ph-arrows-out"></i><span>На весь экран</span>';
            entry.fsBtn.title = isFs ? 'Выйти из полноэкранного режима' : 'Развернуть на весь экран';
        }
    }

    bindWebSocketEvents() {
        this.ws.on('quality', (q) => applyConnectionDot(this.wsDot, q));

        this.ws.on('open', () => {
            this.ws.send({
                type: 'call:join',
                chatId: this.chatId,
                mode: 'video',
                micOn: this.isMicOn,
                camOn: this.isCamOn
            });
        });

        this.ws.on('close', () => {
            // Состояние индикатора обновляется через событие 'quality'
        });

        this.ws.on('call:error', (msg) => {
            this.showErrorScreen('Не удалось подключиться к звонку', msg.message || 'Доступ запрещён.');
        });

        this.ws.on('call:joined', async (msg) => {
            this.joined = true;
            this.updateModeBadge(msg.mode || this.mode);
            const peerList = msg.peers || [];
            // Новичок создаёт WebRTC-соединение и отправляет offer каждому уже присутствующему участнику
            for (const peer of peerList) {
                await this.connectToPeer(peer, true);
            }
            this.updateGridLayout();
        });

        this.ws.on('call:peer-joined', async (msg) => {
            if (!msg.peer) return;
            await this.connectToPeer(msg.peer, false);
            this.updateGridLayout();
            showCallToast(`${msg.peer.displayName} присоединился(лась)`, 'info');
        });

        this.ws.on('call:offer', async (msg) => {
            const entry = this.peers.get(msg.fromConnectionId)
                || await this.connectToPeer({ connectionId: msg.fromConnectionId, displayName: 'Участник' }, false);
            if (!entry) return;

            try {
                await entry.pc.setRemoteDescription(new RTCSessionDescription(msg.sdp));
                await this.flushPendingIce(entry);
                const answer = await entry.pc.createAnswer();
                await entry.pc.setLocalDescription(answer);
                this.ws.send({
                    type: 'call:answer',
                    targetConnectionId: msg.fromConnectionId,
                    sdp: entry.pc.localDescription
                });
            } catch (err) {
                console.error('Ошибка обработки offer:', err);
            }
        });

        this.ws.on('call:answer', async (msg) => {
            const entry = this.peers.get(msg.fromConnectionId);
            if (!entry) return;
            try {
                await entry.pc.setRemoteDescription(new RTCSessionDescription(msg.sdp));
                await this.flushPendingIce(entry);
            } catch (err) {
                console.error('Ошибка обработки answer:', err);
            }
        });

        this.ws.on('call:ice', async (msg) => {
            const entry = this.peers.get(msg.fromConnectionId);
            if (!entry || !msg.candidate) return;
            const ice = new RTCIceCandidate(msg.candidate);
            if (entry.pc.remoteDescription && entry.pc.remoteDescription.type) {
                try { await entry.pc.addIceCandidate(ice); } catch {}
            } else {
                entry.pendingIce.push(ice);
            }
        });

        this.ws.on('call:peer-state', (msg) => {
            const entry = this.peers.get(msg.connectionId);
            if (!entry) return;
            entry.peer.micOn = !!msg.micOn;
            entry.peer.camOn = !!msg.camOn;
            entry.peer.screenSharing = !!msg.screenSharing;
            this.updatePeerTileVisuals(entry);
        });

        this.ws.on('call:peer-left', (msg) => {
            const entry = this.peers.get(msg.connectionId);
            if (!entry) return;
            const name = entry.peer.displayName || 'Участник';
            this.removePeer(msg.connectionId);
            showCallToast(`${name} покинул(а) звонок`, 'info');
        });

        this.ws.on('call:ended', (msg) => {
            this.cleanupMedia();
            this.showErrorScreen('Звонок завершён', msg.reason || 'Звонок был завершён.');
        });
    }

    async startCall() {
        await this.acquireInitialMedia();
        this.ws.connect();
    }

    async acquireInitialMedia() {
        if (!navigator.mediaDevices?.getUserMedia) {
            showCallToast('Браузер не поддерживает захват камеры/микрофона. Режим прослушивания.', 'info');
            this.localStream = new MediaStream();
            this.updateUI();
            return;
        }

        const wantVideo = this.mode === 'video';
        try {
            this.localStream = await navigator.mediaDevices.getUserMedia({ audio: true, video: wantVideo });
            this.isMicOn = this.localStream.getAudioTracks().length > 0;
            this.isCamOn = wantVideo && this.localStream.getVideoTracks().length > 0;
        } catch {
            // Запасной вариант: пробуем только микрофон
            try {
                this.localStream = await navigator.mediaDevices.getUserMedia({ audio: true, video: false });
                this.isMicOn = this.localStream.getAudioTracks().length > 0;
                this.isCamOn = false;
                if (wantVideo) showCallToast('Камера недоступна — подключение только со звуком.', 'info');
            } catch {
                // Режим наблюдателя/слушателя (если на ПК нет микрофона и камеры)
                this.localStream = new MediaStream();
                this.isMicOn = false;
                this.isCamOn = false;
                showCallToast('Микрофон и камера недоступны — режим прослушивания.', 'info');
            }
        }

        if (this.localVideo && this.localStream.getVideoTracks().length > 0) {
            this.localVideo.srcObject = this.localStream;
        }
        this.updateUI();
    }

    // ========== WEBRTC PEER CONNECTION ==========
    async connectToPeer(peer, shouldCreateOffer) {
        if (!peer || !peer.connectionId) return null;
        if (peer.userId && this.user && peer.userId === this.user.idUser) return null;
        if (this.peers.has(peer.connectionId)) return this.peers.get(peer.connectionId);

        const pc = new RTCPeerConnection({ iceServers: ICE_SERVERS });
        const remoteStream = new MediaStream();
        const tileParts = this.createPeerTile(peer, remoteStream);

        const entry = {
            pc,
            peer: { ...peer },
            stream: remoteStream,
            pendingIce: [],
            ...tileParts
        };
        this.peers.set(peer.connectionId, entry);

        // Добавляем локальные треки (учитывая демонстрацию экрана)
        const activeVideoTrack = this.screenStream?.getVideoTracks()[0]
            || this.localStream?.getVideoTracks()[0]
            || null;
        const activeAudioTrack = this.localStream?.getAudioTracks()[0] || null;

        if (activeAudioTrack) {
            pc.addTrack(activeAudioTrack, this.localStream);
        } else if (shouldCreateOffer) {
            pc.addTransceiver('audio', { direction: 'recvonly' });
        }

        if (activeVideoTrack) {
            pc.addTrack(activeVideoTrack, this.screenStream || this.localStream);
        } else if (shouldCreateOffer) {
            pc.addTransceiver('video', { direction: 'recvonly' });
        }

        pc.onicecandidate = (ev) => {
            if (ev.candidate) {
                this.ws.send({
                    type: 'call:ice',
                    targetConnectionId: peer.connectionId,
                    candidate: ev.candidate
                });
            }
        };

        pc.ontrack = (ev) => {
            const track = ev.track;
            if (!remoteStream.getTracks().some(t => t.id === track.id)) {
                remoteStream.addTrack(track);
            }
            entry.videoEl.srcObject = remoteStream;
            entry.audioEl.srcObject = remoteStream;
            entry.audioEl.play?.().catch(() => {});
            this.updatePeerTileVisuals(entry);

            track.onunmute = () => this.updatePeerTileVisuals(entry);
            track.onmute = () => this.updatePeerTileVisuals(entry);
            track.onended = () => this.updatePeerTileVisuals(entry);
        };

        pc.onconnectionstatechange = () => {
            if (pc.connectionState === 'failed') {
                pc.restartIce?.();
            }
        };

        this.updatePeerTileVisuals(entry);

        if (shouldCreateOffer) {
            try {
                const offer = await pc.createOffer();
                await pc.setLocalDescription(offer);
                this.ws.send({
                    type: 'call:offer',
                    targetConnectionId: peer.connectionId,
                    sdp: pc.localDescription
                });
            } catch (err) {
                console.error('Ошибка создания offer:', err);
            }
        }

        return entry;
    }

    async flushPendingIce(entry) {
        while (entry.pendingIce.length) {
            const ice = entry.pendingIce.shift();
            try { await entry.pc.addIceCandidate(ice); } catch {}
        }
    }

    async renegotiateAllPeers() {
        for (const [connId, entry] of this.peers.entries()) {
            try {
                const offer = await entry.pc.createOffer();
                await entry.pc.setLocalDescription(offer);
                this.ws.send({
                    type: 'call:offer',
                    targetConnectionId: connId,
                    sdp: entry.pc.localDescription
                });
            } catch (err) {
                console.error('Ошибка renegotiate:', err);
            }
        }
    }

    async replaceOrAddVideoTrack(newTrack) {
        let needsRenegotiation = false;
        for (const entry of this.peers.values()) {
            const sender = entry.pc.getSenders().find(s => s.track?.kind === 'video');
            if (sender) {
                await sender.replaceTrack(newTrack);
            } else if (newTrack) {
                entry.pc.addTrack(newTrack, this.screenStream || this.localStream);
                needsRenegotiation = true;
            }
        }
        if (needsRenegotiation) await this.renegotiateAllPeers();
    }

    async replaceOrAddAudioTrack(newTrack) {
        let needsRenegotiation = false;
        for (const entry of this.peers.values()) {
            const sender = entry.pc.getSenders().find(s => s.track?.kind === 'audio');
            if (sender) {
                await sender.replaceTrack(newTrack);
            } else if (newTrack) {
                entry.pc.addTrack(newTrack, this.localStream);
                needsRenegotiation = true;
            }
        }
        if (needsRenegotiation) await this.renegotiateAllPeers();
    }

    // ========== ПЛИТКИ УЧАСТНИКОВ ==========
    createPeerTile(peer, remoteStream) {
        const tileEl = document.createElement('div');
        tileEl.className = 'call-tile';
        tileEl.dataset.connId = peer.connectionId;

        const videoEl = document.createElement('video');
        videoEl.autoplay = true;
        videoEl.playsInline = true;
        videoEl.muted = true; // звук идёт через отдельный <audio> для стабильного воспроизведения в аудио-режиме
        videoEl.className = 'hidden';
        videoEl.srcObject = remoteStream;

        const audioEl = document.createElement('audio');
        audioEl.autoplay = true;
        audioEl.playsInline = true;
        audioEl.srcObject = remoteStream;

        const placeholderEl = document.createElement('div');
        placeholderEl.className = 'flex flex-col items-center justify-center gap-3 z-10';
        placeholderEl.innerHTML = `
            <div class="w-20 h-20 rounded-full bg-gray-700 border-2 border-gray-600 flex items-center justify-center text-2xl font-bold text-gray-200">
                ${getInitials(peer.displayName)}
            </div>
            <span class="text-xs text-gray-400">${peer.role === 'teacher' ? 'Преподаватель' : 'Участник'}</span>
        `;

        const labelEl = document.createElement('div');
        labelEl.className = 'call-tile-label';
        const nameSpan = document.createElement('span');
        nameSpan.textContent = peer.displayName || 'Участник';
        const micIconEl = document.createElement('i');
        micIconEl.className = 'ph ph-microphone-slash text-red-400';
        const screenIconEl = document.createElement('i');
        screenIconEl.className = 'ph ph-monitor text-blue-400 hidden';

        const fsBtn = document.createElement('button');
        fsBtn.type = 'button';
        fsBtn.className = 'call-tile-fs-btn';
        fsBtn.title = 'Развернуть на весь экран';
        fsBtn.innerHTML = '<i class="ph ph-arrows-out"></i><span>На весь экран</span>';
        fsBtn.addEventListener('click', (e) => {
            e.stopPropagation();
            this.toggleElementFullscreen(tileEl);
        });
        videoEl.addEventListener('dblclick', () => {
            if (!videoEl.classList.contains('hidden')) {
                this.toggleElementFullscreen(tileEl);
            }
        });

        labelEl.appendChild(nameSpan);
        labelEl.appendChild(micIconEl);
        labelEl.appendChild(screenIconEl);

        tileEl.appendChild(videoEl);
        tileEl.appendChild(audioEl);
        tileEl.appendChild(placeholderEl);
        tileEl.appendChild(fsBtn);
        tileEl.appendChild(labelEl);
        this.gridEl?.appendChild(tileEl);

        return { tileEl, videoEl, audioEl, placeholderEl, micIconEl, screenIconEl, fsBtn };
    }

    updatePeerTileVisuals(entry) {
        const hasLiveVideo = entry.stream.getVideoTracks().some(t => t.readyState === 'live');
        const showVideo = hasLiveVideo && (entry.peer.camOn || entry.peer.screenSharing);

        entry.videoEl.classList.toggle('hidden', !showVideo);
        entry.videoEl.classList.toggle('screen-video', !!entry.peer.screenSharing);
        entry.tileEl.classList.toggle('is-sharing', !!entry.peer.screenSharing);
        entry.placeholderEl.classList.toggle('hidden', showVideo);
        entry.micIconEl.classList.toggle('hidden', !!entry.peer.micOn);
        entry.screenIconEl.classList.toggle('hidden', !entry.peer.screenSharing);
        if (entry.fsBtn) {
            entry.fsBtn.classList.toggle('available', showVideo);
        }
        if (!showVideo && this.isElementFullscreen(entry.tileEl)) {
            this.exitFullscreen();
        }
    }

    removePeer(connectionId) {
        const entry = this.peers.get(connectionId);
        if (!entry) return;
        try { entry.pc.close(); } catch {}
        entry.tileEl.remove();
        this.peers.delete(connectionId);
        this.updateGridLayout();
    }

    updateGridLayout() {
        const total = 1 + this.peers.size;
        if (this.countLabel) this.countLabel.textContent = `Участников: ${total}`;
        if (!this.gridEl) return;

        this.gridEl.classList.remove('call-grid-1', 'call-grid-2', 'call-grid-4', 'call-grid-6', 'call-grid-9');
        if (total <= 1) this.gridEl.classList.add('call-grid-1');
        else if (total === 2) this.gridEl.classList.add('call-grid-2');
        else if (total <= 4) this.gridEl.classList.add('call-grid-4');
        else if (total <= 6) this.gridEl.classList.add('call-grid-6');
        else this.gridEl.classList.add('call-grid-9');
    }

    updateModeBadge(mode) {
        this.mode = mode === 'audio' ? 'audio' : 'video';

        if (this.camBtn) {
            this.camBtn.classList.remove('hidden');
            this.camBtn.style.display = '';
        }
    }

    // ========== УПРАВЛЕНИЕ МИКРОФОНОМ, КАМЕРОЙ И ЭКРАНОМ ==========
    async toggleMic() {
        let track = this.localStream?.getAudioTracks()[0];
        if (!track) {
            try {
                const s = await navigator.mediaDevices.getUserMedia({ audio: true });
                track = s.getAudioTracks()[0];
                this.localStream.addTrack(track);
                await this.replaceOrAddAudioTrack(track);
                this.isMicOn = true;
            } catch {
                showCallToast('Не удалось получить доступ к микрофону', 'error');
                return;
            }
        } else {
            track.enabled = !track.enabled;
            this.isMicOn = track.enabled;
        }
        this.broadcastState();
        this.updateUI();
    }

    async toggleCamera() {
        let track = this.localStream?.getVideoTracks()[0];
        if (!track) {
            try {
                const s = await navigator.mediaDevices.getUserMedia({ video: true });
                track = s.getVideoTracks()[0];
                this.localStream.addTrack(track);
                if (this.localVideo) this.localVideo.srcObject = this.localStream;
                if (!this.isScreenSharing) await this.replaceOrAddVideoTrack(track);
                this.isCamOn = true;
            } catch {
                showCallToast('Камера не найдена или доступ запрещён', 'error');
                return;
            }
        } else {
            track.enabled = !track.enabled;
            this.isCamOn = track.enabled;
        }
        this.broadcastState();
        this.updateUI();
    }

    setSharePreviewVisible(visible) {
        this.isSharePreviewVisible = Boolean(visible && this.isScreenSharing);
        if (this.screenShareOverlay) {
            this.screenShareOverlay.classList.toggle('hidden', !this.isSharePreviewVisible);
            this.screenShareOverlay.classList.toggle('flex', this.isSharePreviewVisible);
        }
        this.updateUI();
    }

    async toggleScreenShare() {
        if (this.screenStream) {
            await this.stopScreenShare();
            return;
        }

        if (!navigator.mediaDevices?.getDisplayMedia) {
            showCallToast('Демонстрация экрана не поддерживается', 'error');
            return;
        }

        try {
            this.screenStream = await navigator.mediaDevices.getDisplayMedia({ video: true });
            const screenTrack = this.screenStream.getVideoTracks()[0];
            this.isScreenSharing = true;

            if (this.screenShareVideo) this.screenShareVideo.srcObject = this.screenStream;
            this.setSharePreviewVisible(true);

            await this.replaceOrAddVideoTrack(screenTrack);
            this.broadcastState();
            this.updateUI();

            screenTrack.onended = () => this.stopScreenShare();
        } catch {
            // Пользователь отменил выбор экрана
        }
    }

    async stopScreenShare() {
        if (this.isElementFullscreen(this.screenShareOverlay)) {
            await this.exitFullscreen();
        }
        if (this.screenStream) {
            this.screenStream.getTracks().forEach(t => t.stop());
            this.screenStream = null;
        }
        this.isScreenSharing = false;
        this.isSharePreviewVisible = false;
        this.screenShareOverlay?.classList.add('hidden');
        this.screenShareOverlay?.classList.remove('flex');
        if (this.screenShareVideo) this.screenShareVideo.srcObject = null;

        const camTrack = this.localStream?.getVideoTracks()[0] || null;
        await this.replaceOrAddVideoTrack(camTrack);
        this.broadcastState();
        this.updateUI();
    }

    broadcastState() {
        this.ws.send({
            type: 'call:state',
            micOn: this.isMicOn,
            camOn: this.isCamOn,
            screenSharing: this.isScreenSharing
        });
    }

    updateUI() {
        if (this.micBtn) {
            if (this.isMicOn) {
                this.micBtn.innerHTML = '<i class="ph ph-microphone text-xl text-white"></i>';
                this.micBtn.style.backgroundColor = '#4a5a90';
                this.micMutedIcon?.classList.add('hidden');
            } else {
                this.micBtn.innerHTML = '<i class="ph ph-microphone-slash text-xl text-red-400"></i>';
                this.micBtn.style.backgroundColor = '#374151';
                this.micMutedIcon?.classList.remove('hidden');
            }
        }

        if (this.camBtn) {
            if (this.isCamOn) {
                this.camBtn.innerHTML = '<i class="ph ph-video-camera text-xl text-white"></i>';
                this.camBtn.style.backgroundColor = '#4a5a90';
                this.localVideo?.classList.remove('hidden');
                this.localPlaceholder?.classList.add('hidden');
            } else {
                this.camBtn.innerHTML = '<i class="ph ph-video-camera-slash text-xl text-red-400"></i>';
                this.camBtn.style.backgroundColor = '#374151';
                this.localVideo?.classList.add('hidden');
                this.localPlaceholder?.classList.remove('hidden');
                if (this.localStatusSub) {
                    this.localStatusSub.textContent = this.mode === 'audio' ? 'Голосовой вызов' : 'Камера выключена';
                }
            }
        }

        if (this.shareBtn) {
            if (this.isScreenSharing) {
                this.shareBtn.classList.add('share-btn-active');
                this.shareBtn.style.backgroundColor = '';
                this.shareBtn.title = 'Остановить демонстрацию экрана';
                this.shareBtn.innerHTML = '<i class="ph ph-stop-circle text-lg text-white"></i><span>Остановить демонстрацию</span>';
                this.localScreenIcon?.classList.remove('hidden');
            } else {
                this.shareBtn.classList.remove('share-btn-active');
                this.shareBtn.style.backgroundColor = '#374151';
                this.shareBtn.title = 'Демонстрация экрана';
                this.shareBtn.innerHTML = '<i class="ph ph-monitor text-xl text-white"></i>';
                this.localScreenIcon?.classList.add('hidden');
            }
        }

        if (this.toggleSharePreviewBtn) {
            if (this.isScreenSharing) {
                this.toggleSharePreviewBtn.classList.remove('hidden');
                this.toggleSharePreviewBtn.classList.add('flex');
                if (this.isSharePreviewVisible) {
                    this.toggleSharePreviewBtn.innerHTML = '<i class="ph ph-eye-slash text-lg"></i><span>Скрыть</span>';
                    this.toggleSharePreviewBtn.title = 'Скрыть окно предпросмотра';
                } else {
                    this.toggleSharePreviewBtn.innerHTML = '<i class="ph ph-eye text-lg"></i><span>Показать</span>';
                    this.toggleSharePreviewBtn.title = 'Показать окно предпросмотра';
                }
            } else {
                this.toggleSharePreviewBtn.classList.add('hidden');
                this.toggleSharePreviewBtn.classList.remove('flex');
            }
        }
    }

    // ========== ЗАВЕРШЕНИЕ И ОЧИСТКА ==========
    async leaveCall(endForAll = false) {
        if (this.ended) return;
        this.ended = true;

        this.ws.send({ type: 'call:leave', chatId: this.chatId, endForAll });
        if (endForAll) {
            try { await apiFetch(`/api/chats/${this.chatId}/call/end`, { method: 'POST' }); } catch {}
        }

        this.cleanupMedia();
        window.close();
        setTimeout(() => this.redirectBack(), 150);
    }

    cleanupMedia() {
        this.ws.disconnect();
        for (const entry of this.peers.values()) {
            try { entry.pc.close(); } catch {}
        }
        this.peers.clear();
        if (this.localStream) {
            this.localStream.getTracks().forEach(t => t.stop());
            this.localStream = null;
        }
        if (this.screenStream) {
            this.screenStream.getTracks().forEach(t => t.stop());
            this.screenStream = null;
        }
    }

    showErrorScreen(title, message) {
        const banner = document.getElementById('callErrorBanner');
        const t = document.getElementById('callErrorTitle');
        const m = document.getElementById('callErrorMsg');
        if (t) t.textContent = title;
        if (m) m.textContent = message;
        if (banner) {
            banner.classList.remove('hidden');
            banner.classList.add('flex');
        }
    }

    redirectBack() {
        if (this.user?.role === 'teacher') location.href = 'chatT.html';
        else if (this.user?.role === 'admin') location.href = 'adminPan.html';
        else location.href = 'chatS.html';
    }
}
