import { apiFetch as rawApiFetch, authUrl, clearSession } from './auth.js';
import { WsClient, applyConnectionDot } from './wsClient.js';

// ========== УТИЛИТЫ ==========
export const $ = s => document.querySelector(s);

export const escapeHtml = s => String(s ?? '')
    .replace(/&/g, '&amp;').replace(/</g, '&lt;')
    .replace(/>/g, '&gt;').replace(/"/g, '&quot;');

export const plural = (n, one, few, many) => {
    const m10 = Math.abs(n) % 10, m100 = Math.abs(n) % 100;
    if (m10 === 1 && m100 !== 11) return one;
    if (m10 >= 2 && m10 <= 4 && (m100 < 10 || m100 >= 20)) return few;
    return many;
};

export function formatTime(iso) {
    if (!iso) return '';
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return '';
    return d.toLocaleTimeString('ru-RU', { hour: '2-digit', minute: '2-digit' });
}

export function formatFileSize(bytes) {
    if (!bytes || bytes <= 0) return '0 Б';
    if (bytes < 1024) return `${bytes} Б`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} КБ`;
    return `${(bytes / (1024 * 1024)).toFixed(2)} МБ`;
}

export function getInitials(name) {
    const parts = String(name || '?').trim().split(/\s+/).filter(Boolean);
    if (parts.length >= 2) return (parts[0][0] + parts[1][0]).toUpperCase();
    return (parts[0] || '?').slice(0, 2).toUpperCase();
}

export function formatDuration(sec) {
    if (typeof sec !== 'number' || Number.isNaN(sec) || sec < 0) return '';
    const s = Math.round(sec);
    const m = Math.floor(s / 60);
    const r = String(s % 60).padStart(2, '0');
    return `${m}:${r}`;
}

export async function downloadAttachment(fileUrl, fileName) {
    if (!fileUrl) return;
    try {
        const sep = fileUrl.includes('?') ? '&' : '?';
        const res = await apiFetch(`${fileUrl}${sep}download=1`);
        if (!res.ok) {
            const err = await res.json().catch(() => ({}));
            showToast(err.error || 'Не удалось скачать файл (файл недоступен)', 'error');
            return;
        }
        const blob = await res.blob();
        const objectUrl = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = objectUrl;
        a.download = fileName || 'file';
        document.body.appendChild(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(objectUrl), 15000);
    } catch (err) {
        if (err?.message !== 'Unauthorized') {
            showToast('Ошибка при скачивании файла', 'error');
        }
    }
}

export const QUICK_EMOJIS = ['👍', '❤️', '✅', '👀', '🔥', '❓', '👏', '😂'];
const MAX_UPLOAD_BYTES = 50 * 1024 * 1024; // 50 МБ

// ========== ВСПЛЫВАЮЩИЕ УВЕДОМЛЕНИЯ ==========
export function showToast(message, type = 'error') {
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

// ========== ГЛОБАЛЬНОЕ СОСТОЯНИЕ И WEBSOCKET ==========
export const chatState = {
    chats: [],
    activeChatId: null,
    user: null,
    messages: []
};

export const wsClient = new WsClient();

let onChatSelectedHook = null;
let onCallStatusHook = null;
export function setOnChatSelected(hook) { onChatSelectedHook = hook; }
export function setOnCallStatusChanged(hook) { onCallStatusHook = hook; }

// ========== ОБЕРТКА API С JWT ==========
export async function apiFetch(url, options) {
    try {
        return await rawApiFetch(url, options);
    } catch (error) {
        if (error.message !== 'Unauthorized') {
            showToast('Ошибка соединения с сервером', 'error');
        }
        throw error;
    }
}

// ========== ЗАГРУЗКА СПИСКА ЧАТОВ ==========
export async function refreshChats() {
    if (!chatState.user) return;
    try {
        const res = await apiFetch('/api/chats');
        if (!res.ok) return;
        chatState.chats = await res.json();
    } catch {
        return;
    }

    const searchVal = $('#search')?.value || '';
    renderChatList(searchVal);

    if (chatState.activeChatId) {
        const active = chatState.chats.find(c => c.idChat === chatState.activeChatId);
        if (!active) {
            clearActiveChat();
        } else {
            updateActiveChatHeader(active);
            if (onChatSelectedHook) onChatSelectedHook(active);
        }
    }
}

function updateActiveChatHeader(chat) {
    $('#chatTitle').textContent = chat.title;
    $('#chatSubtitle').textContent = chat.membersCount + ' ' +
        plural(chat.membersCount, 'участник', 'участника', 'участников') +
        (chat.isOpen ? '' : ' • только чтение');

    const banner = $('#activeCallBanner');
    if (banner) {
        if (chat.hasActiveCall) {
            const textEl = $('#activeCallBannerText');
            if (textEl) textEl.textContent = 'Идёт видеозвонок';
            banner.classList.remove('hidden');
            banner.classList.add('flex');
        } else {
            banner.classList.add('hidden');
            banner.classList.remove('flex');
        }
    }
}

// ========== РЕНДЕР СПИСКА ЧАТОВ + ГЛОБАЛЬНЫЙ ПОИСК ==========
let globalSearchTimer = null;

export function renderChatList(filter, messageMatches = null) {
    const chatListEl = $('#chatList');
    if (!chatListEl) return;

    const { chats, activeChatId } = chatState;
    const q = (filter || '').trim().toLowerCase();
    const list = chats.filter(c => !q || c.title.toLowerCase().includes(q));
    chatListEl.innerHTML = '';

    if (!list.length && (!messageMatches || !messageMatches.length)) {
        chatListEl.innerHTML =
            '<div class="text-center text-text-muted text-sm py-8 px-4 select-none">' +
            '<i class="ph ph-chats-circle text-3xl block mb-2 opacity-50"></i>' +
            `<div>${q ? 'Ничего не найдено' : 'Нет чатов'}</div></div>`;
        return;
    }

    const template = document.getElementById('tmpl-chat-item');
    const fragment = document.createDocumentFragment();

    if (q && list.length) {
        const hdr = document.createElement('div');
        hdr.className = 'search-section-label';
        hdr.textContent = 'Чаты';
        fragment.appendChild(hdr);
    }

    list.forEach(c => {
        const clone = template.content.cloneNode(true);
        const item = clone.querySelector('.chat-item');

        if (c.idChat === activeChatId) {
            item.classList.add('chat-item-active', 'bg-[#eef2ff]');
        }
        clone.querySelector('.chat-name').textContent = c.title;

        const sub = c.lastMessage
            ? c.lastMessage
            : (c.membersCount + ' ' + plural(c.membersCount, 'участник', 'участника', 'участников') +
               (c.isOpen ? '' : ' • закрыт'));
        clone.querySelector('.chat-last').textContent = sub;

        // Мета-правый блок (звонок + непрочитанные)
        const metaWrap = clone.querySelector('.chat-meta-right');
        if (metaWrap) {
            if (c.hasActiveCall) {
                const dot = document.createElement('span');
                dot.className = 'chat-call-dot';
                dot.title = 'Идёт видеозвонок';
                metaWrap.appendChild(dot);
            }
            if (c.unreadCount > 0 && c.idChat !== activeChatId) {
                const badge = document.createElement('span');
                badge.className = 'chat-badge';
                badge.textContent = c.unreadCount > 99 ? '99+' : String(c.unreadCount);
                metaWrap.appendChild(badge);
            }
        }

        item.addEventListener('click', () => selectChat(c.idChat));
        fragment.appendChild(clone);
    });

    // Результаты глобального поиска по сообщениям
    if (q && messageMatches && messageMatches.length) {
        const hdr = document.createElement('div');
        hdr.className = 'search-section-label mt-2';
        hdr.textContent = `Сообщения (${messageMatches.length})`;
        fragment.appendChild(hdr);

        messageMatches.forEach(m => {
            const el = document.createElement('div');
            el.className = 'search-msg-item';
            const snippet = m.info || m.fileName || '';
            el.innerHTML = `
                <div class="flex items-center justify-between gap-2 mb-0.5">
                    <span class="text-xs font-semibold text-primary truncate">${escapeHtml(m.chatTitle || 'Чат')}</span>
                    <span class="text-[11px] text-text-muted shrink-0">${formatTime(m.dispatchTime)}</span>
                </div>
                <div class="text-xs text-text-muted truncate">${escapeHtml(m.authorName || '')}: ${escapeHtml(snippet)}</div>
            `;
            el.addEventListener('click', async () => {
                await selectChat(m.idChat);
                scrollToMessage(m.idMessage);
            });
            fragment.appendChild(el);
        });
    }

    chatListEl.appendChild(fragment);
}

function handleGlobalSearch(value) {
    renderChatList(value);
    clearTimeout(globalSearchTimer);
    const q = (value || '').trim();
    if (q.length < 2) return;

    globalSearchTimer = setTimeout(async () => {
        try {
            const res = await apiFetch(`/api/chats/search?q=${encodeURIComponent(q)}`);
            if (!res.ok) return;
            const data = await res.json();
            if (($('#search')?.value || '').trim() === q) {
                renderChatList(q, data.messages || []);
            }
        } catch {}
    }, 250);
}

function scrollToMessage(messageId) {
    const el = document.querySelector(`.message-item[data-id="${messageId}"]`);
    if (!el) return;
    el.scrollIntoView({ behavior: 'smooth', block: 'center' });
    el.classList.remove('message-highlight');
    void el.offsetWidth;
    el.classList.add('message-highlight');
}

// ========== ВЫБОР ЧАТА ==========
export async function selectChat(id) {
    const chat = chatState.chats.find(c => c.idChat === id);
    if (!chat) return;

    cancelEditing();
    stopVoiceRecording(true);
    chatState.activeChatId = id;
    localStorage.setItem('activeChatId', String(id));

    updateActiveChatHeader(chat);

    $('#chatActions').classList.remove('hidden');
    $('#chatActions').classList.add('flex');
    $('#chatFooterEmpty').classList.add('hidden');
    $('#chatFooterEmpty').classList.remove('flex');

    chat.unreadCount = 0;
    renderChatList($('#search')?.value || '');

    await loadMessages(id, { scrollToBottom: true });

    if (window.matchMedia('(max-width: 767px)').matches) {
        window.__closeMobileSidebar?.();
    }

    if (onChatSelectedHook) onChatSelectedHook(chat);
}

// ========== ОЧИСТКА АКТИВНОГО ЧАТА ==========
export function clearActiveChat() {
    cancelEditing();
    stopVoiceRecording(true);
    chatState.activeChatId = null;
    chatState.messages = [];
    $('#chatTitle').textContent = '—';
    $('#chatSubtitle').textContent = '';
    $('#chatActions').classList.add('hidden');
    $('#chatActions').classList.remove('flex');
    $('#chatFooter').classList.add('hidden');
    $('#chatFooter').classList.remove('flex');
    $('#chatFooterLocked')?.classList.add('hidden');
    $('#chatFooterLocked')?.classList.remove('flex');
    $('#activeCallBanner')?.classList.add('hidden');
    $('#activeCallBanner')?.classList.remove('flex');
    $('#chatFooterEmpty').classList.remove('hidden');
    $('#chatFooterEmpty').classList.add('flex');
    $('#messagesArea').innerHTML =
        '<div class="flex-1 flex flex-col items-center justify-center text-text-muted select-none gap-2">' +
        '<i class="ph ph-chats-circle text-5xl opacity-40"></i>' +
        '<div class="text-base">Выберите или создайте чат</div></div>';
}

// ========== ЗАГРУЗКА И РЕНДЕР СООБЩЕНИЙ ==========
export async function loadMessages(chatId, opts = {}) {
    if (!chatId) return;
    const messagesAreaEl = $('#messagesArea');
    let msgs = [];
    try {
        const res = await apiFetch(`/api/chats/${chatId}/messages`);
        if (!res.ok) return;
        msgs = await res.json();
    } catch { return; }

    if (chatState.activeChatId !== chatId) return;

    const wasNearBottom = opts.scrollToBottom ||
        (messagesAreaEl.scrollHeight - messagesAreaEl.scrollTop - messagesAreaEl.clientHeight < 120);
    const prevLastId = chatState.messages.length ? chatState.messages[chatState.messages.length - 1].idMessage : 0;

    chatState.messages = msgs;

    if (!msgs.length) {
        messagesAreaEl.innerHTML =
            '<div class="flex-1 flex flex-col items-center justify-center text-text-muted select-none gap-2">' +
            '<i class="ph ph-chat-circle-dots text-5xl opacity-40"></i>' +
            '<div class="text-base">Чат пока пустой</div></div>';
        return;
    }

    const user = chatState.user;
    const fragment = document.createDocumentFragment();
    const tmplOwn = document.getElementById('tmpl-message-own');
    const tmplOther = document.getElementById('tmpl-message-other');
    const isStaff = user.role === 'teacher' || user.role === 'admin';

    msgs.forEach(m => {
        const isOwn = m.idUser === user.idUser;
        const template = isOwn ? tmplOwn : tmplOther;
        const clone = template.content.cloneNode(true);
        const msgWrap = clone.querySelector('.message-item');

        msgWrap.dataset.id = String(m.idMessage);
        msgWrap.dataset.userid = String(m.idUser);
        msgWrap.dataset.text = m.info || '';
        msgWrap.dataset.type = m.msgType || 'text';

        if (!isOwn) {
            const authorEl = clone.querySelector('.msg-author-name');
            if (authorEl) {
                const roleBadge = m.authorRole === 'teacher' ? ' (Преподаватель)' :
                    m.authorRole === 'admin' ? ' (Администратор)' : '';
                authorEl.textContent = (m.authorName || 'Пользователь') + roleBadge;
            }
        }

        const bubble = clone.querySelector('.bubble-text');
        renderMessageContent(bubble, m, isOwn);

        // Метаданные внутри пузырька: время, (изм.), просмотры
        const meta = document.createElement('div');
        meta.className = `msg-meta ${isOwn ? 'msg-meta-own' : 'msg-meta-other'}`;

        if (m.editedAt) {
            const ed = document.createElement('span');
            ed.textContent = 'изм.';
            meta.appendChild(ed);
        }

        const timeSpan = document.createElement('span');
        timeSpan.textContent = formatTime(m.dispatchTime);
        meta.appendChild(timeSpan);

        // Счётчик просмотров для своих сообщений (и для преподавателя на любых сообщениях)
        if (isOwn || isStaff) {
            const readBtn = document.createElement('button');
            readBtn.type = 'button';
            readBtn.className = `read-pill ${isOwn ? '' : 'read-pill-other'}`;
            const readCount = m.readCount || 0;
            const total = m.totalRecipients || 0;
            readBtn.title = `Просмотрено: ${readCount} из ${total}. Нажмите для списка.`;
            readBtn.innerHTML = `<i class="ph ${readCount > 0 ? 'ph-checks' : 'ph-check'}"></i><span>${readCount}/${total}</span>`;
            readBtn.addEventListener('click', (ev) => {
                ev.stopPropagation();
                openReadStatusModal(m.idMessage);
            });
            meta.appendChild(readBtn);
        }
        bubble.appendChild(meta);

        // Реакции под пузырьком
        const reactionsHost = clone.querySelector('.msg-reactions-host');
        if (reactionsHost && m.reactions && m.reactions.length) {
            const bar = document.createElement('div');
            bar.className = `reactions-bar ${isOwn ? 'reactions-bar-own' : 'reactions-bar-other'}`;
            m.reactions.forEach(rx => {
                const chip = document.createElement('button');
                chip.type = 'button';
                chip.className = `reaction-chip ${rx.reactedByMe ? 'reacted' : ''}`;
                chip.title = (rx.users || []).join(', ');
                chip.innerHTML = `<span>${escapeHtml(rx.emoji)}</span><span>${rx.count}</span>`;
                chip.addEventListener('click', (ev) => {
                    ev.stopPropagation();
                    toggleReaction(m.idMessage, rx.emoji);
                });
                bar.appendChild(chip);
            });
            reactionsHost.appendChild(bar);
        }

        // Кнопка быстрой реакции при наведении (открывает меню ТОЛЬКО с реакциями)
        const reactBtn = document.createElement('button');
        reactBtn.type = 'button';
        reactBtn.className = 'quick-react-btn';
        reactBtn.title = 'Поставить реакцию';
        reactBtn.innerHTML = '<i class="ph ph-smiley"></i>';
        reactBtn.addEventListener('click', (ev) => {
            ev.stopPropagation();
            openReactionsPopover(ev.clientX, ev.clientY, m.idMessage);
        });
        msgWrap.appendChild(reactBtn);

        fragment.appendChild(clone);
    });

    const prevScrollTop = messagesAreaEl.scrollTop;
    messagesAreaEl.innerHTML = '';
    messagesAreaEl.appendChild(fragment);

    const newLastId = msgs[msgs.length - 1].idMessage;
    if (wasNearBottom || newLastId !== prevLastId) {
        messagesAreaEl.scrollTop = messagesAreaEl.scrollHeight;
    } else {
        messagesAreaEl.scrollTop = prevScrollTop;
    }

    // Автоматически отмечаем сообщения как прочитанные, если вкладка активна
    if (document.visibilityState === 'visible') {
        markChatAsRead(chatId, newLastId);
    }
}

function renderMessageContent(bubble, m, isOwn) {
    const type = m.msgType || 'text';
    const mediaUrl = m.fileUrl ? authUrl(m.fileUrl) : '';
    const downloadUrl = m.fileUrl ? authUrl(`${m.fileUrl}?download=1`) : '';

    if (type === 'call' || m.info === '[CALL]' || m.info === '[AUDIO_CALL]') {
        const isAudio = m.info === '[AUDIO_CALL]';
        const icon = isAudio ? 'ph-phone-call' : 'ph-video-camera';
        const label = isAudio ? 'Присоединиться к голосовому звонку' : 'Присоединиться к видеозвонку';

        bubble.classList.remove(
            'bg-primary/20', 'text-primary', 'bg-slate-600'
        );
        bubble.style.backgroundColor = '';
        bubble.style.color = '';

        if (isOwn) {
            bubble.classList.remove('bg-white', 'text-text-main', 'border', 'border-[#f0f0f0]');
            bubble.classList.add('bg-msg-own', 'text-white');
        } else {
            bubble.classList.remove('bg-msg-own', 'text-white');
            bubble.classList.add('bg-white', 'text-text-main', 'border', 'border-[#f0f0f0]');
        }

        const callDiv = document.createElement('div');
        callDiv.className = 'flex items-center gap-2 cursor-pointer hover:opacity-90 py-1';
        callDiv.innerHTML = `<i class="ph-fill ${icon} text-xl"></i><span class="font-medium">${label}</span>`;
        callDiv.addEventListener('click', () => joinCallFromChat(m.idChat, isAudio ? 'audio' : 'video'));
        bubble.appendChild(callDiv);
        return;
    }

    if (type === 'image' && mediaUrl) {
        const img = document.createElement('img');
        img.src = mediaUrl;
        img.alt = m.fileName || 'Изображение';
        img.className = 'msg-media-img';
        img.loading = 'lazy';
        img.addEventListener('click', () => openLightbox(mediaUrl, m.fileName || 'Изображение', m.fileUrl));
        bubble.appendChild(img);

        if (m.info) {
            const cap = document.createElement('div');
            cap.className = 'mt-2';
            cap.textContent = m.info;
            bubble.appendChild(cap);
        }
        return;
    }

    if (type === 'video' && mediaUrl) {
        const vid = document.createElement('video');
        vid.src = mediaUrl;
        vid.controls = true;
        vid.preload = 'metadata';
        vid.className = 'msg-media-video';
        bubble.appendChild(vid);

        const row = document.createElement('div');
        row.className = 'flex items-center justify-between gap-2 mt-1.5 text-xs opacity-90';
        const nameSpan = document.createElement('span');
        nameSpan.className = 'truncate';
        nameSpan.textContent = `${m.fileName || 'Видео'} (${formatFileSize(m.fileSize)})`;
        const dlBtn = document.createElement('button');
        dlBtn.type = 'button';
        dlBtn.className = 'underline shrink-0 bg-transparent border-none text-inherit cursor-pointer p-0';
        dlBtn.textContent = 'Скачать';
        dlBtn.addEventListener('click', (ev) => {
            ev.stopPropagation();
            downloadAttachment(m.fileUrl, m.fileName || 'video.mp4');
        });
        row.appendChild(nameSpan);
        row.appendChild(dlBtn);
        bubble.appendChild(row);

        if (m.info) {
            const cap = document.createElement('div');
            cap.className = 'mt-1.5';
            cap.textContent = m.info;
            bubble.appendChild(cap);
        }
        return;
    }

    if (type === 'voice' && mediaUrl) {
        const wrap = document.createElement('div');
        wrap.className = `msg-voice-wrap ${isOwn ? 'msg-voice-own' : 'msg-voice-other'}`;

        const icon = document.createElement('i');
        icon.className = 'ph-fill ph-microphone text-xl shrink-0';

        const audio = document.createElement('audio');
        audio.src = mediaUrl;
        audio.preload = 'metadata';
        audio.className = 'msg-voice-audio';

        const playBtn = document.createElement('button');
        playBtn.type = 'button';
        playBtn.className = 'msg-voice-btn';
        playBtn.title = 'Воспроизвести';
        playBtn.innerHTML = '<i class="ph-fill ph-play"></i>';

        const track = document.createElement('div');
        track.className = 'msg-voice-track';
        const fill = document.createElement('div');
        fill.className = 'msg-voice-fill';
        track.appendChild(fill);

        const timeSpan = document.createElement('span');
        timeSpan.className = 'msg-voice-time';

        function getDuration() {
            if (Number.isFinite(audio.duration) && audio.duration > 0) return audio.duration;
            if (typeof m.durationSec === 'number' && m.durationSec > 0) return m.durationSec;
            return 0;
        }

        function updateProgress() {
            const dur = getDuration();
            const cur = audio.currentTime || 0;
            const pct = dur > 0 ? Math.min(100, (cur / dur) * 100) : 0;
            fill.style.width = pct + '%';
            const curStr = formatDuration(cur);
            const durStr = formatDuration(dur);
            timeSpan.textContent = dur > 0 ? `${curStr} / ${durStr}` : curStr;
        }

        audio.addEventListener('loadedmetadata', () => {
            if (audio.duration === Infinity || Number.isNaN(audio.duration)) {
                const onDur = () => {
                    audio.removeEventListener('timeupdate', onDur);
                    audio.currentTime = 0;
                    updateProgress();
                };
                audio.addEventListener('timeupdate', onDur);
                try { audio.currentTime = 1e101; } catch {}
            } else {
                updateProgress();
            }
        });

        let retriedViaBlob = false;
        audio.addEventListener('error', async () => {
            if (retriedViaBlob || !m.fileUrl) return;
            retriedViaBlob = true;
            try {
                const res = await rawApiFetch(m.fileUrl);
                if (!res.ok) return;
                const blob = await res.blob();
                const objUrl = URL.createObjectURL(blob);
                audio.src = objUrl;
                audio.load();
            } catch {}
        });

        let isDragging = false;

        function seekFromClientX(clientX) {
            const rect = track.getBoundingClientRect();
            if (!rect.width) return;
            const ratio = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
            const dur = getDuration();
            if (dur > 0) {
                audio.currentTime = ratio * dur;
                updateProgress();
            }
        }

        playBtn.addEventListener('click', async () => {
            if (!audio.paused) {
                audio.pause();
                return;
            }
            if (audio.ended) audio.currentTime = 0;
            try {
                await audio.play();
            } catch (err) {
                console.error('Voice play error:', err);
                try {
                    const res = await rawApiFetch(m.fileUrl);
                    if (!res.ok) throw new Error('HTTP ' + res.status);
                    const blob = await res.blob();
                    audio.src = URL.createObjectURL(blob);
                    audio.load();
                    await audio.play();
                } catch (e2) {
                    console.error('Voice blob fallback error:', e2);
                    showToast('Не удалось воспроизвести голосовое сообщение', 'error');
                }
            }
        });

        audio.addEventListener('play', () => {
            playBtn.innerHTML = '<i class="ph-fill ph-pause"></i>';
            playBtn.title = 'Пауза';
        });
        audio.addEventListener('pause', () => {
            playBtn.innerHTML = '<i class="ph-fill ph-play"></i>';
            playBtn.title = 'Воспроизвести';
        });
        audio.addEventListener('ended', () => {
            playBtn.innerHTML = '<i class="ph-fill ph-play"></i>';
            updateProgress();
        });
        audio.addEventListener('timeupdate', () => {
            if (!isDragging) updateProgress();
        });
        audio.addEventListener('durationchange', updateProgress);

        track.addEventListener('pointerdown', (e) => {
            e.preventDefault();
            isDragging = true;
            try { track.setPointerCapture(e.pointerId); } catch {}
            seekFromClientX(e.clientX);
        });
        track.addEventListener('pointermove', (e) => {
            if (!isDragging) return;
            seekFromClientX(e.clientX);
        });
        track.addEventListener('pointerup', (e) => {
            isDragging = false;
            try { track.releasePointerCapture(e.pointerId); } catch {}
        });
        track.addEventListener('pointercancel', () => { isDragging = false; });

        wrap.appendChild(icon);
        wrap.appendChild(playBtn);
        wrap.appendChild(track);
        wrap.appendChild(timeSpan);
        wrap.appendChild(audio);

        bubble.appendChild(wrap);
        return;
    }

    if (type === 'file' && m.fileUrl) {
        const card = document.createElement('a');
        card.href = downloadUrl;
        card.download = m.fileName || 'file';
        card.className = `msg-file-card ${isOwn ? '' : 'msg-file-card-other'}`;
        card.innerHTML = `
            <div class="msg-file-icon"><i class="ph ph-file-arrow-down"></i></div>
            <div class="min-w-0 flex-1">
                <div class="text-sm font-medium truncate">${escapeHtml(m.fileName || 'Файл')}</div>
                <div class="text-xs opacity-75">${formatFileSize(m.fileSize)} • Скачать</div>
            </div>
        `;
        card.addEventListener('click', (ev) => {
            ev.preventDefault();
            ev.stopPropagation();
            downloadAttachment(m.fileUrl, m.fileName || 'file');
        });
        bubble.appendChild(card);

        if (m.info) {
            const cap = document.createElement('div');
            cap.className = 'mt-2';
            cap.textContent = m.info;
            bubble.appendChild(cap);
        }
        return;
    }

    // Обычный текст
    const textDiv = document.createElement('div');
    textDiv.textContent = m.info || '';
    bubble.appendChild(textDiv);
}

// ========== ПРИСОЕДИНЕНИЕ К ЗВОНКУ БЕЗ ПЕРЕЗАГРУЗКИ УЖЕ ОТКРЫТОЙ ВКЛАДКИ ==========
const openCallTabs = new Map();

function isWindowOnCallPage(win) {
    if (!win || win.closed) return false;
    try {
        return Boolean(win.location && win.location.pathname.endsWith('call.html'));
    } catch {
        return false;
    }
}

function tryFocusExistingCallTab(chatId) {
    const cached = openCallTabs.get(chatId);
    if (isWindowOnCallPage(cached)) {
        cached.focus();
        return true;
    }
    return false;
}

/**
 * Синхронно открывает/находит вкладку звонка прямо внутри обработчика клика
 * (до любых `await`), чтобы браузерный блокировщик всплывающих окон никогда её не блокировал.
 */
function reserveCallTabSync(chatId) {
    if (tryFocusExistingCallTab(chatId)) {
        return { win: openCallTabs.get(chatId), alreadyInCall: true };
    }
    const targetName = `call_tab_${chatId}`;
    const win = window.open('', targetName);
    if (!win) return { win: null, alreadyInCall: false };

    openCallTabs.set(chatId, win);
    const alreadyInCall = isWindowOnCallPage(win);
    if (!alreadyInCall) {
        try {
            if (!win.location.href || win.location.href === 'about:blank') {
                win.document.title = 'Подключение к видеозвонку...';
                win.document.body.style.cssText = 'margin:0;height:100vh;display:flex;align-items:center;justify-content:center;background:#0f1115;color:#e5e7eb;font-family:system-ui,sans-serif;';
                win.document.body.textContent = 'Подключение к видеозвонку...';
            }
        } catch {}
    }
    win.focus();
    return { win, alreadyInCall };
}

function navigateReservedCallTab(reserved, url) {
    if (!reserved || !reserved.win || reserved.win.closed) {
        // Фоллбэк: если браузер заблокировал новую вкладку — открываем звонок в текущей вкладке
        location.href = url;
        return;
    }
    if (!reserved.alreadyInCall) {
        reserved.win.location.href = url;
    }
    reserved.win.focus();
}

export async function joinCallFromChat(chatId) {
    if (tryFocusExistingCallTab(chatId)) return;

    const chat = chatState.chats.find(c => c.idChat === chatId);
    const title = encodeURIComponent(chat ? chat.title : `Чат #${chatId}`);
    const targetUrl = `call.html?chatId=${chatId}&mode=video&title=${title}`;

    // Синхронно резервируем вкладку в контексте клика пользователя
    const reserved = reserveCallTabSync(chatId);
    if (chat?.hasActiveCall) {
        navigateReservedCallTab(reserved, targetUrl);
        return;
    }

    try {
        const res = await apiFetch(`/api/chats/${chatId}/call/status`);
        if (!res.ok) {
            if (reserved.win && !reserved.alreadyInCall) reserved.win.close();
            return;
        }
        const st = await res.json();

        if (st.active) {
            navigateReservedCallTab(reserved, targetUrl);
        } else if (chatState.user && (chatState.user.role === 'teacher' || chatState.user.role === 'admin')) {
            await startCallForChat(chatId, 'video', reserved);
        } else {
            if (reserved.win && !reserved.alreadyInCall) reserved.win.close();
            showToast('Звонок уже завершён преподавателем', 'info');
        }
    } catch {
        if (reserved.win && !reserved.alreadyInCall) reserved.win.close();
    }
}

export async function startCallForChat(chatId, mode = 'video', existingReserved = null) {
    const chat = chatState.chats.find(c => c.idChat === chatId);
    if (chat?.hasActiveCall && tryFocusExistingCallTab(chatId)) return;

    const reserved = existingReserved || reserveCallTabSync(chatId);
    const title = encodeURIComponent(chat ? chat.title : `Чат #${chatId}`);
    try {
        const res = await apiFetch(`/api/chats/${chatId}/call/start`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ mode: 'video' })
        });
        if (!res.ok) {
            if (reserved.win && !reserved.alreadyInCall) reserved.win.close();
            const err = await res.json().catch(() => ({}));
            showToast(err.error || 'Не удалось начать звонок', 'error');
            return;
        }
        navigateReservedCallTab(reserved, `call.html?chatId=${chatId}&mode=video&title=${title}`);
    } catch {
        if (reserved.win && !reserved.alreadyInCall) reserved.win.close();
    }
}

// ========== ПРОЧТЕНИЯ (READ RECEIPTS) И РЕАКЦИИ ==========
let lastMarkedReadKey = '';

async function markChatAsRead(chatId, lastMessageId) {
    if (!chatId || !lastMessageId) return;
    const key = `${chatId}:${lastMessageId}`;
    if (key === lastMarkedReadKey) return;
    lastMarkedReadKey = key;

    try {
        await apiFetch(`/api/chats/${chatId}/read`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ lastMessageId })
        });
    } catch {
        lastMarkedReadKey = '';
    }
}

export async function openReadStatusModal(messageId) {
    const modal = $('#readStatusModal');
    const body = $('#readStatusBody');
    const summaryEl = $('#readStatusSummary');
    if (!modal || !body) return;

    body.innerHTML = '<div class="py-6 text-center text-sm text-gray-400">Загрузка...</div>';
    if (summaryEl) summaryEl.textContent = '';
    modal.classList.remove('hidden');
    modal.classList.add('flex');

    try {
        const res = await apiFetch(`/api/messages/${messageId}/reads`);
        if (!res.ok) {
            const err = await res.json().catch(() => ({}));
            body.innerHTML = `<div class="py-6 text-center text-sm text-red-500">${escapeHtml(err.error || 'Нет доступа к просмотру списка')}</div>`;
            return;
        }
        const data = await res.json();
        const pct = data.totalRecipients > 0
            ? Math.round((data.readCount / data.totalRecipients) * 100)
            : 100;

        if (summaryEl) {
            summaryEl.innerHTML = `
                <div class="flex items-center justify-between text-xs text-gray-500 mb-1">
                    <span>Прочитали: <strong class="text-primary">${data.readCount}</strong> из <strong>${data.totalRecipients}</strong></span>
                    <span>${pct}%</span>
                </div>
                <div class="w-full h-2 bg-gray-100 rounded-full overflow-hidden">
                    <div class="h-full bg-primary transition-all" style="width:${pct}%"></div>
                </div>
            `;
        }

        let html = '';

        if (data.readers && data.readers.length) {
            html += `<div class="text-xs font-bold text-gray-400 uppercase tracking-wider mt-2 mb-1">Прочитали (${data.readers.length})</div>`;
            data.readers.forEach(r => {
                const grp = r.studyGroup ? ` <span class="text-xs text-gray-400">(${escapeHtml(r.studyGroup)})</span>` : '';
                html += `
                    <div class="flex items-center justify-between py-2 border-b border-gray-100 last:border-0">
                        <div class="flex items-center gap-3 min-w-0 flex-1 pr-3">
                            <div class="w-8 h-8 rounded-full bg-primary/10 text-primary flex items-center justify-center font-bold text-xs shrink-0">${escapeHtml(getInitials(r.fullName))}</div>
                            <span class="text-sm text-text-main truncate">${escapeHtml(r.fullName)}${grp}</span>
                        </div>
                        <span class="text-xs text-gray-400 shrink-0">${formatTime(r.readAt)}</span>
                    </div>
                `;
            });
        } else {
            html += '<div class="py-3 text-center text-sm text-gray-400">Пока никто не прочитал</div>';
        }

        if (data.unread && data.unread.length) {
            html += `<div class="text-xs font-bold text-gray-400 uppercase tracking-wider mt-4 mb-1">Не прочитали (${data.unread.length})</div>`;
            data.unread.forEach(u => {
                const grp = u.studyGroup ? ` <span class="text-xs text-gray-400">(${escapeHtml(u.studyGroup)})</span>` : '';
                html += `
                    <div class="flex items-center justify-between py-2 border-b border-gray-100 last:border-0 opacity-75">
                        <div class="flex items-center gap-3 min-w-0 flex-1 pr-3">
                            <div class="w-8 h-8 rounded-full bg-gray-100 text-gray-500 flex items-center justify-center font-bold text-xs shrink-0">${escapeHtml(getInitials(u.fullName))}</div>
                            <span class="text-sm text-gray-600 truncate">${escapeHtml(u.fullName)}${grp}</span>
                        </div>
                        <span class="text-xs text-gray-400 shrink-0">—</span>
                    </div>
                `;
            });
        }

        body.innerHTML = html;
    } catch {
        body.innerHTML = '<div class="py-6 text-center text-sm text-red-500">Ошибка загрузки данных</div>';
    }
}

async function toggleReaction(messageId, emoji) {
    try {
        const res = await apiFetch(`/api/messages/${messageId}/reactions`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ emoji })
        });
        if (res.ok && chatState.activeChatId) {
            await loadMessages(chatState.activeChatId);
        }
    } catch {}
}

// ========== ОТПРАВКА И РЕДАКТИРОВАНИЕ СООБЩЕНИЯ ==========
let activeContextMsg = null;
let editingMessageId = null;

function cancelEditing() {
    editingMessageId = null;
    const input = $('#message');
    if (input) {
        input.value = '';
        input.style.height = 'auto';
    }
    const banner = $('#editBanner');
    if (banner) {
        banner.classList.add('hidden');
        banner.classList.remove('flex');
    }
}

export async function sendMessage() {
    const messageInput = $('#message');
    const text = messageInput.value.trim();
    const { activeChatId, user } = chatState;
    if (!text || !activeChatId) return;

    if (editingMessageId) {
        try {
            const res = await apiFetch(`/api/messages/${editingMessageId}`, {
                method: 'PUT',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ info: text })
            });
            if (res.ok) {
                cancelEditing();
                await loadMessages(activeChatId);
                showToast('Сообщение изменено', 'success');
            } else {
                const err = await res.json().catch(() => ({}));
                showToast(err.error || 'Не удалось изменить сообщение', 'error');
            }
        } catch {}
        return;
    }

    try {
        const res = await apiFetch('/api/messages', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ idChat: activeChatId, idUser: user.idUser, info: text })
        });
        if (res.ok) {
            messageInput.value = '';
            messageInput.style.height = 'auto';
            await loadMessages(activeChatId, { scrollToBottom: true });
        } else {
            const err = await res.json().catch(() => ({}));
            showToast(err.error || 'Не удалось отправить сообщение', 'error');
        }
    } catch {}
}

// ========== ЗАГРУЗКА ФАЙЛОВ, ФОТО, ВИДЕО (ДО 50 МБ) ==========
export async function uploadAttachment(file, kind = 'file', extra = {}) {
    const { activeChatId } = chatState;
    if (!activeChatId || !file) return;

    if (file.size === 0) {
        showToast('Файл пустой и не может быть отправлен', 'error');
        return;
    }

    if (file.size > MAX_UPLOAD_BYTES) {
        showToast('Максимальный размер файла — 50 МБ', 'error');
        return;
    }

    const messageInput = $('#message');
    const caption = kind === 'voice' ? '' : (messageInput?.value.trim() || '');

    const fd = new FormData();
    fd.append('file', file, file.name || `upload_${Date.now()}`);
    fd.append('kind', kind);
    if (caption) fd.append('caption', caption);
    if (typeof extra.durationSec === 'number' && extra.durationSec >= 0) {
        fd.append('durationSec', String(Math.round(extra.durationSec)));
    }

    showToast(kind === 'voice' ? 'Отправка голосового сообщения...' : `Загрузка «${file.name}»...`, 'info');

    try {
        const res = await apiFetch(`/api/chats/${activeChatId}/upload`, {
            method: 'POST',
            body: fd
        });
        if (res.ok) {
            if (caption && messageInput) {
                messageInput.value = '';
                messageInput.style.height = 'auto';
            }
            await loadMessages(activeChatId, { scrollToBottom: true });
            showToast(kind === 'voice' ? 'Голосовое сообщение отправлено' : 'Файл отправлен', 'success');
        } else {
            const err = await res.json().catch(() => ({}));
            showToast(err.error || 'Не удалось загрузить файл', 'error');
        }
    } catch {}
}

function createHiddenFileInput(accept, onFile) {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = accept;
    input.className = 'hidden';
    input.addEventListener('change', () => {
        const file = input.files?.[0];
        if (file) onFile(file);
        input.value = '';
    });
    document.body.appendChild(input);
    return input;
}

// ========== ЗАПИСЬ ГОЛОСОВЫХ СООБЩЕНИЙ ==========
let mediaRecorder = null;
let audioChunks = [];
let voiceStream = null;
let voiceTimer = null;
let voiceSeconds = 0;
let voiceStartedAt = 0;
let voiceCancelled = false;

async function startVoiceRecording() {
    if (!chatState.activeChatId) return;
    if (mediaRecorder && mediaRecorder.state === 'recording') {
        stopVoiceRecording(false);
        return;
    }

    if (!navigator.mediaDevices?.getUserMedia || typeof MediaRecorder === 'undefined') {
        showToast('Запись голоса не поддерживается в этом браузере (требуется HTTPS или localhost)', 'error');
        return;
    }

    try {
        voiceStream = await navigator.mediaDevices.getUserMedia({ audio: true });
    } catch {
        showToast('Нет доступа к микрофону. Разрешите доступ в браузере.', 'error');
        return;
    }

    const mimeCandidates = ['audio/webm;codecs=opus', 'audio/webm', 'audio/ogg;codecs=opus', 'audio/ogg', 'audio/mp4'];
    const supportedMime = mimeCandidates.find(m => {
        try { return MediaRecorder.isTypeSupported(m); } catch { return false; }
    }) || '';

    audioChunks = [];
    voiceCancelled = false;
    try {
        mediaRecorder = supportedMime
            ? new MediaRecorder(voiceStream, { mimeType: supportedMime })
            : new MediaRecorder(voiceStream);
    } catch {
        mediaRecorder = new MediaRecorder(voiceStream);
    }

    mediaRecorder.ondataavailable = (e) => {
        if (e.data && e.data.size > 0) audioChunks.push(e.data);
    };

    mediaRecorder.onstop = async () => {
        clearInterval(voiceTimer);
        hideVoiceBar();
        const elapsedSec = Math.max(1, Math.round((Date.now() - voiceStartedAt) / 1000));
        if (voiceStream) {
            voiceStream.getTracks().forEach(t => t.stop());
            voiceStream = null;
        }
        if (voiceCancelled) return;
        if (!audioChunks.length) {
            showToast('Запись слишком короткая — попробуйте записать ещё раз', 'info');
            return;
        }

        const rawType = mediaRecorder.mimeType || supportedMime || 'audio/webm';
        const cleanType = rawType.split(';')[0].trim().toLowerCase() || 'audio/webm';
        const ext = cleanType.includes('ogg') ? 'ogg' : cleanType.includes('mp4') ? 'm4a' : 'webm';
        const blob = new Blob(audioChunks, { type: cleanType });
        if (blob.size === 0) {
            showToast('Не удалось записать аудио с микрофона', 'error');
            return;
        }
        const file = new File([blob], `voice_${Date.now()}.${ext}`, { type: cleanType });
        await uploadAttachment(file, 'voice', { durationSec: elapsedSec });
    };

    voiceStartedAt = Date.now();
    voiceSeconds = 0;
    mediaRecorder.start(250);
    showVoiceBar();
    updateVoiceTimer();
    voiceTimer = setInterval(() => {
        voiceSeconds++;
        updateVoiceTimer();
        if (voiceSeconds >= 300) stopVoiceRecording(false); // макс. 5 минут
    }, 1000);
}

function stopVoiceRecording(cancel = false) {
    voiceCancelled = cancel;
    if (mediaRecorder && mediaRecorder.state !== 'inactive') {
        try {
            if (!cancel && mediaRecorder.state === 'recording' && typeof mediaRecorder.requestData === 'function') {
                mediaRecorder.requestData();
            }
        } catch {}
        mediaRecorder.stop();
    } else {
        clearInterval(voiceTimer);
        hideVoiceBar();
    }
}

function showVoiceBar() {
    const bar = $('#voiceRecordingBar');
    if (bar) {
        bar.classList.remove('hidden');
        bar.classList.add('flex');
    }
}

function hideVoiceBar() {
    const bar = $('#voiceRecordingBar');
    if (bar) {
        bar.classList.add('hidden');
        bar.classList.remove('flex');
    }
}

function updateVoiceTimer() {
    const el = $('#voiceRecordTimer');
    if (!el) return;
    const m = String(Math.floor(voiceSeconds / 60)).padStart(2, '0');
    const s = String(voiceSeconds % 60).padStart(2, '0');
    el.textContent = `${m}:${s}`;
}

// ========== ЛАЙТБОКС ДЛЯ ИЗОБРАЖЕНИЙ ==========
let lightboxCurrentFile = { url: '', title: 'image' };

function openLightbox(src, title, rawFileUrl) {
    lightboxCurrentFile = { url: rawFileUrl || src, title: title || 'image' };

    let overlay = document.getElementById('imageLightbox');
    if (!overlay) {
        overlay = document.createElement('div');
        overlay.id = 'imageLightbox';
        overlay.className = 'lightbox-overlay';
        overlay.innerHTML = `
            <div class="lightbox-toolbar">
                <button id="lightboxDownload" type="button" class="lightbox-btn" title="Скачать изображение">
                    <i class="ph ph-download-simple text-lg"></i>
                    <span>Скачать</span>
                </button>
                <button id="lightboxClose" type="button" class="lightbox-btn lightbox-close-btn" title="Закрыть (Esc)">
                    <i class="ph ph-x"></i>
                </button>
            </div>
            <img id="lightboxImg" src="" alt="">
            <div id="lightboxCaption" class="lightbox-caption"></div>
        `;
        overlay.addEventListener('click', (e) => {
            if (e.target.closest('#lightboxDownload')) {
                e.stopPropagation();
                downloadAttachment(lightboxCurrentFile.url, lightboxCurrentFile.title);
                return;
            }
            if (e.target === overlay || e.target.closest('#lightboxClose')) {
                overlay.classList.remove('visible');
            }
        });
        document.body.appendChild(overlay);
    }
    overlay.querySelector('#lightboxImg').src = src;
    overlay.querySelector('#lightboxCaption').textContent = title || '';
    overlay.classList.add('visible');
}

// ========== ОТДЕЛЬНОЕ МЕНЮ РЕАКЦИЙ (ТОЛЬКО РЕАКЦИИ) ==========
let activeReactionMessageId = null;

function closeReactionsPopover() {
    const pop = document.getElementById('reactionsPopover');
    if (pop) pop.classList.add('hidden');
    activeReactionMessageId = null;
}

function openReactionsPopover(clientX, clientY, messageId) {
    if (!messageId || !chatState.user) return;
    $('#messageContextMenu')?.classList.add('hidden');
    activeReactionMessageId = messageId;

    let pop = document.getElementById('reactionsPopover');
    if (!pop) {
        pop = document.createElement('div');
        pop.id = 'reactionsPopover';
        pop.className = 'reactions-popover hidden';
        QUICK_EMOJIS.forEach(em => {
            const b = document.createElement('button');
            b.type = 'button';
            b.className = 'ctx-react-emoji';
            b.textContent = em;
            b.title = `Реакция ${em}`;
            b.addEventListener('click', (ev) => {
                ev.stopPropagation();
                const targetId = activeReactionMessageId;
                closeReactionsPopover();
                if (targetId) toggleReaction(targetId, em);
            });
            pop.appendChild(b);
        });
        document.body.appendChild(pop);
    }

    pop.classList.remove('hidden');
    const popW = pop.offsetWidth || 270;
    const popH = pop.offsetHeight || 44;
    let x = clientX - popW / 2;
    let y = clientY - popH - 8;
    if (x < 8) x = 8;
    if (x + popW > window.innerWidth - 8) x = window.innerWidth - popW - 8;
    if (y < 8) y = clientY + 12;
    pop.style.left = `${x}px`;
    pop.style.top = `${y}px`;
}

// ========== КОНТЕКСТНОЕ МЕНЮ СООБЩЕНИЙ (ТОЛЬКО ДЕЙСТВИЯ, БЕЗ РЕАКЦИЙ) ==========
function openContextMenuAt(clientX, clientY, msgItem) {
    closeReactionsPopover();
    if (!msgItem || !chatState.user) return;

    const msgId = parseInt(msgItem.dataset.id, 10);
    if (!msgId) return;

    activeContextMsg = {
        id: msgId,
        userId: parseInt(msgItem.dataset.userid, 10),
        text: msgItem.dataset.text || '',
        type: msgItem.dataset.type || 'text'
    };

    const isOwn = activeContextMsg.userId === chatState.user.idUser;
    const isStaff = chatState.user.role === 'teacher' || chatState.user.role === 'admin';

    const editBtn = $('#ctxEditBtn');
    const readBtn = $('#ctxReadBtn');
    const delBtn = $('#ctxDeleteBtn');
    const menu = $('#messageContextMenu');
    if (!menu) return;

    const canEdit = isOwn && activeContextMsg.type !== 'call';
    const canRead = isOwn || isStaff;
    const canDelete = isOwn || isStaff;

    // Если для этого сообщения у пользователя нет доступных действий — ничего не показываем
    if (!canEdit && !canRead && !canDelete) {
        menu.classList.add('hidden');
        return;
    }

    if (editBtn) editBtn.classList.toggle('hidden', !canEdit);
    if (readBtn) readBtn.classList.toggle('hidden', !canRead);
    if (delBtn) delBtn.classList.toggle('hidden', !canDelete);

    menu.classList.remove('hidden');

    const menuWidth = menu.offsetWidth || 220;
    const menuHeight = menu.offsetHeight || 140;
    let x = clientX;
    let y = clientY;
    if (x + menuWidth > window.innerWidth) x = Math.max(8, window.innerWidth - menuWidth - 8);
    if (y + menuHeight > window.innerHeight) y = Math.max(8, window.innerHeight - menuHeight - 8);
    menu.style.left = `${x}px`;
    menu.style.top = `${y}px`;
}

// ========== ОБЩИЕ ОБРАБОТЧИКИ ==========
let handlersBound = false;

export function setupSharedChatHandlers() {
    if (handlersBound) return;
    handlersBound = true;

    const sendBtn = $('#sendBtn');
    const messageInput = $('#message');
    const searchInput = $('#search');
    const toggleSidebar = $('#toggleSidebar');
    const attachBtn = $('#attachBtn');
    const voiceBtn = $('#voiceBtn');
    const attachMenu = $('#attachMenu');
    const attachImageBtn = $('#attachImageBtn');
    const attachVideoBtn = $('#attachVideoBtn');
    const attachFileBtn = $('#attachFileBtn');

    const closeAttachMenu = () => attachMenu?.classList.add('hidden');

    // Скрытые input[type=file] для фото, видео, документов
    const imgPicker = createHiddenFileInput('image/*', (f) => uploadAttachment(f, 'image'));
    const vidPicker = createHiddenFileInput('video/*', (f) => uploadAttachment(f, 'video'));
    const docPicker = createHiddenFileInput('*/*', (f) => uploadAttachment(f, 'file'));

    if (sendBtn) sendBtn.addEventListener('click', sendMessage);

    if (messageInput) {
        messageInput.addEventListener('keydown', e => {
            if (e.key === 'Enter' && !e.shiftKey) {
                e.preventDefault();
                sendMessage();
            } else if (e.key === 'Escape' && editingMessageId) {
                cancelEditing();
            }
        });
        messageInput.addEventListener('input', () => {
            messageInput.style.height = 'auto';
            messageInput.style.height = Math.min(messageInput.scrollHeight, 140) + 'px';
        });
        // Вставка скриншота из буфера обмена (Ctrl+V)
        messageInput.addEventListener('paste', (e) => {
            const items = e.clipboardData?.items;
            if (!items) return;
            for (const item of items) {
                if (item.kind === 'file') {
                    const file = item.getAsFile();
                    if (file) {
                        e.preventDefault();
                        const kind = file.type.startsWith('image/') ? 'image' :
                            file.type.startsWith('video/') ? 'video' : 'file';
                        uploadAttachment(file, kind);
                        break;
                    }
                }
            }
        });
    }

    if (searchInput) searchInput.addEventListener('input', e => handleGlobalSearch(e.target.value));

    if (toggleSidebar) {
        const sb = $('#sidebar');
        const backdrop = $('#sidebarBackdrop');
        const isMobile = () => window.matchMedia('(max-width: 767px)').matches;

        const closeMobileSidebar = () => {
            sb?.classList.remove('sidebar-mobile-open');
            backdrop?.classList.remove('visible');
        };
        const openMobileSidebar = () => {
            sb?.classList.add('sidebar-mobile-open');
            backdrop?.classList.add('visible');
        };

        toggleSidebar.addEventListener('click', () => {
            if (!sb) return;
            if (isMobile()) {
                if (sb.classList.contains('sidebar-mobile-open')) closeMobileSidebar();
                else openMobileSidebar();
                return;
            }
            sb.classList.toggle('sidebar-hidden');
            localStorage.setItem('sidebarHidden', String(sb.classList.contains('sidebar-hidden')));
        });

        backdrop?.addEventListener('click', closeMobileSidebar);

        if (!isMobile() && localStorage.getItem('sidebarHidden') === 'true') {
            sb?.classList.add('sidebar-hidden');
        }

        window.addEventListener('resize', () => {
            if (!isMobile()) closeMobileSidebar();
        });

        window.__closeMobileSidebar = closeMobileSidebar;
    }

    if (attachBtn && attachMenu) {
        attachBtn.addEventListener('click', (e) => {
            e.stopPropagation();
            if (!attachMenu.classList.contains('hidden')) {
                attachMenu.classList.add('hidden');
                return;
            }
            const rect = attachBtn.getBoundingClientRect();
            attachMenu.style.bottom = (window.innerHeight - rect.top + 10) + 'px';
            attachMenu.style.left = rect.left + 'px';
            attachMenu.classList.remove('hidden');
        });
    }

    attachImageBtn?.addEventListener('click', () => { closeAttachMenu(); imgPicker.click(); });
    attachVideoBtn?.addEventListener('click', () => { closeAttachMenu(); vidPicker.click(); });
    attachFileBtn?.addEventListener('click', () => { closeAttachMenu(); docPicker.click(); });

    // Drag & Drop файлов в область чата
    const messagesArea = $('#messagesArea');
    const dropOverlay = $('#dropOverlay');
    if (messagesArea && dropOverlay) {
        let dragCounter = 0;
        const canDropNow = () => chatState.activeChatId && !$('#chatFooter')?.classList.contains('hidden');
        messagesArea.addEventListener('dragenter', (e) => {
            if (!canDropNow()) return;
            e.preventDefault();
            dragCounter++;
            dropOverlay.classList.add('visible');
        });
        messagesArea.addEventListener('dragover', (e) => {
            if (!canDropNow()) return;
            e.preventDefault();
        });
        messagesArea.addEventListener('dragleave', () => {
            dragCounter = Math.max(0, dragCounter - 1);
            if (dragCounter === 0) dropOverlay.classList.remove('visible');
        });
        messagesArea.addEventListener('drop', (e) => {
            dragCounter = 0;
            dropOverlay.classList.remove('visible');
            if (!canDropNow()) return;
            e.preventDefault();
            const file = e.dataTransfer?.files?.[0];
            if (file) {
                const kind = file.type.startsWith('image/') ? 'image' :
                    file.type.startsWith('video/') ? 'video' : 'file';
                uploadAttachment(file, kind);
            }
        });
    }

    // Голосовые сообщения
    voiceBtn?.addEventListener('click', startVoiceRecording);
    $('#cancelVoiceBtn')?.addEventListener('click', () => stopVoiceRecording(true));
    $('#sendVoiceBtn')?.addEventListener('click', () => stopVoiceRecording(false));

    // Баннер активного звонка
    $('#joinActiveCallBtn')?.addEventListener('click', () => {
        if (!chatState.activeChatId) return;
        const chat = chatState.chats.find(c => c.idChat === chatState.activeChatId);
        joinCallFromChat(chatState.activeChatId, chat?.activeCallMode || 'video');
    });

    // Контекстное меню
    document.addEventListener('contextmenu', (e) => {
        const msgItem = e.target.closest('.message-item');
        if (!msgItem) return;
        e.preventDefault();
        e.stopPropagation();
        openContextMenuAt(e.clientX, e.clientY, msgItem);
    });

    document.addEventListener('click', (e) => {
        if (attachMenu && !attachMenu.classList.contains('hidden')) {
            if (!attachMenu.contains(e.target) && !attachBtn?.contains(e.target)) {
                attachMenu.classList.add('hidden');
            }
        }
        const ctx = $('#messageContextMenu');
        if (ctx && !ctx.classList.contains('hidden') && !ctx.contains(e.target)) {
            ctx.classList.add('hidden');
        }
        const pop = document.getElementById('reactionsPopover');
        if (pop && !pop.classList.contains('hidden') && !pop.contains(e.target) && !e.target.closest('.quick-react-btn')) {
            closeReactionsPopover();
        }
    });

    document.addEventListener('keydown', (e) => {
        if (e.key === 'Escape') {
            $('#messageContextMenu')?.classList.add('hidden');
            closeReactionsPopover();
            document.getElementById('imageLightbox')?.classList.remove('visible');
        }
    });

    $('#ctxEditBtn')?.addEventListener('click', () => {
        if (!activeContextMsg) return;
        editingMessageId = activeContextMsg.id;
        messageInput.value = activeContextMsg.text;
        messageInput.focus();
        messageInput.setSelectionRange(messageInput.value.length, messageInput.value.length);
        $('#editBanner')?.classList.remove('hidden');
        $('#editBanner')?.classList.add('flex');
        $('#messageContextMenu')?.classList.add('hidden');
        messageInput.style.height = 'auto';
        messageInput.style.height = Math.min(messageInput.scrollHeight, 140) + 'px';
    });

    $('#cancelEditBtn')?.addEventListener('click', cancelEditing);

    $('#ctxReadBtn')?.addEventListener('click', () => {
        if (!activeContextMsg) return;
        $('#messageContextMenu')?.classList.add('hidden');
        openReadStatusModal(activeContextMsg.id);
    });

    $('#ctxDeleteBtn')?.addEventListener('click', () => {
        if (!activeContextMsg) return;
        const modal = $('#deleteMessageModal');
        modal?.classList.remove('hidden');
        modal?.classList.add('flex');
        $('#messageContextMenu')?.classList.add('hidden');
    });

    $('#cancelDeleteBtn')?.addEventListener('click', () => {
        const modal = $('#deleteMessageModal');
        modal?.classList.add('hidden');
        modal?.classList.remove('flex');
    });

    $('#confirmDeleteBtn')?.addEventListener('click', async () => {
        const modal = $('#deleteMessageModal');
        modal?.classList.add('hidden');
        modal?.classList.remove('flex');
        if (!activeContextMsg) return;

        try {
            const res = await apiFetch(`/api/messages/${activeContextMsg.id}`, { method: 'DELETE' });
            if (res.ok) {
                await loadMessages(chatState.activeChatId);
                showToast('Сообщение удалено', 'info');
            } else {
                const err = await res.json().catch(() => ({}));
                showToast(err.error || 'Не удалось удалить сообщение', 'error');
            }
        } catch {}
    });

    // Закрытие модалки прочтений по клику на фон
    $('#readStatusModal')?.addEventListener('click', (e) => {
        if (e.target === $('#readStatusModal')) {
            $('#readStatusModal').classList.add('hidden');
            $('#readStatusModal').classList.remove('flex');
        }
    });

    // Автоотметка прочтения при возврате на вкладку
    document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'visible' && chatState.activeChatId && chatState.messages.length) {
            const lastId = chatState.messages[chatState.messages.length - 1].idMessage;
            markChatAsRead(chatState.activeChatId, lastId);
        }
    });

    // Статус сети
    const updateOnlineStatus = () => {
        const b = $('#offlineBanner');
        if (b) b.classList.toggle('visible', !navigator.onLine);
    };
    window.addEventListener('online', updateOnlineStatus);
    window.addEventListener('offline', updateOnlineStatus);
    updateOnlineStatus();

    // Выход из аккаунта (уведомляем сервер, чтобы завершить активные звонки преподавателя)
    document.querySelectorAll('a[href="index.html"]').forEach(a => {
        a.addEventListener('click', async (e) => {
            e.preventDefault();
            try {
                await rawApiFetch('/api/logout', { method: 'POST', keepalive: true });
            } catch {}
            wsClient.disconnect();
            clearSession();
            location.href = 'index.html';
        });
    });
}

// ========== ИНИЦИАЛИЗАЦИЯ ЧАТА + WEBSOCKET ==========
export async function initSharedChat(user) {
    chatState.user = user;
    setupSharedChatHandlers();

    const dot = $('#wsStatusDot');
    wsClient.on('quality', (q) => applyConnectionDot(dot, q));
    applyConnectionDot(dot, { state: navigator.onLine ? 'poor' : 'offline' });

    wsClient.on('chat:updated', async (ev) => {
        if (ev.chatId === chatState.activeChatId) {
            await loadMessages(ev.chatId);
        } else {
            await refreshChats();
        }
    });

    wsClient.on('chat:list', async () => {
        await refreshChats();
    });

    wsClient.on('call:status', (ev) => {
        const chat = chatState.chats.find(c => c.idChat === ev.chatId);
        if (chat) {
            chat.hasActiveCall = !!ev.active;
            chat.activeCallMode = ev.active ? (ev.mode || 'video') : null;
            renderChatList($('#search')?.value || '');
            if (ev.chatId === chatState.activeChatId) {
                updateActiveChatHeader(chat);
            }
        }
        if (onCallStatusHook) onCallStatusHook(ev);
    });

    wsClient.connect();
    await refreshChats();

    // Страховочное обновление списка раз в 30 сек (основная доставка идёт мгновенно по WebSocket)
    setInterval(() => {
        if (!wsClient.isConnected && chatState.activeChatId) {
            loadMessages(chatState.activeChatId);
            refreshChats();
        }
    }, 30000);
}
