import { requireRole } from './auth.js';
import * as Shared from './shared.js';

(async function() {
    'use strict';

    const user = await requireRole('student');
    if (!user) return;

    // Профиль внизу сайдбара
    const nameEl = Shared.$('#currentUserName');
    const metaEl = Shared.$('#currentUserMeta');
    const avEl = Shared.$('#userAvatarInitials');
    if (nameEl) nameEl.textContent = user.fullName || user.login;
    if (metaEl) metaEl.textContent = user.studyGroup ? `${user.studyGroup} • № ${user.login}` : `№ ${user.login}`;
    if (avEl) avEl.textContent = Shared.getInitials(user.fullName || user.login);

    // ========== КНОПКИ ЗВОНКА ДЛЯ СТУДЕНТА (ТОЛЬКО ПРИСОЕДИНЕНИЕ К НАЧАТОМУ ПРЕПОДАВАТЕЛЕМ) ==========
    const videoBtn = Shared.$('#videoBtn');
    const audioCallBtn = Shared.$('#audioCallBtn');

    function setStudentCallBtn(btn, active, activeTitle, disabledTitle) {
        if (!btn) return;
        btn.style.backgroundColor = '';
        btn.style.color = '';
        btn.style.borderColor = '';
        if (active) {
            btn.disabled = false;
            btn.className = 'w-[34px] h-[34px] rounded-full flex items-center justify-center cursor-pointer text-xl transition-colors duration-200 shadow-md';
            btn.style.backgroundColor = '#22c55e';
            btn.style.borderColor = '#16a34a';
            btn.style.color = '#ffffff';
            btn.title = activeTitle;
        } else {
            btn.disabled = true;
            btn.className = 'w-[34px] h-[34px] rounded-full flex items-center justify-center text-xl bg-gray-200 text-gray-400 cursor-not-allowed pointer-events-none';
            btn.title = disabledTitle;
        }
    }

    function updateCallButtonState() {
        const chat = Shared.chatState.chats.find(c => c.idChat === Shared.chatState.activeChatId);
        const active = !!(chat && chat.hasActiveCall);
        const mode = chat?.activeCallMode || null;

        setStudentCallBtn(videoBtn, active && mode !== 'audio', 'Присоединиться к видеозвонку', 'Преподаватель ещё не начал видеозвонок');
        setStudentCallBtn(audioCallBtn, active && mode === 'audio', 'Присоединиться к голосовому вызову', 'Преподаватель ещё не начал голосовой вызов');
    }

    videoBtn?.addEventListener('click', () => {
        const chatId = Shared.chatState.activeChatId;
        if (chatId) Shared.joinCallFromChat(chatId, 'video');
    });

    audioCallBtn?.addEventListener('click', () => {
        const chatId = Shared.chatState.activeChatId;
        if (chatId) Shared.joinCallFromChat(chatId, 'audio');
    });

    Shared.setOnChatSelected((chat) => {
        const footer = Shared.$('#chatFooter');
        const locked = Shared.$('#chatFooterLocked');
        if (chat.isOpen) {
            footer.classList.remove('hidden'); footer.classList.add('flex');
            locked.classList.add('hidden'); locked.classList.remove('flex');
        } else {
            footer.classList.add('hidden'); footer.classList.remove('flex');
            locked.classList.remove('hidden'); locked.classList.add('flex');
        }
        updateCallButtonState();
    });

    Shared.setOnCallStatusChanged(() => updateCallButtonState());

    // ========== МОДАЛЬНОЕ ОКНО ИНФОРМАЦИИ ==========
    async function openInfoModal() {
        const c = Shared.chatState.chats.find(x => x.idChat === Shared.chatState.activeChatId);
        if (!c) return;
        Shared.$('#modalChatName').textContent = c.title;
        Shared.$('#modalMembers').textContent = c.membersCount;
        Shared.$('#modalAccess').textContent = c.isOpen ? 'разрешена' : 'запрещена (только чтение)';
        const listEl = Shared.$('#modalMembersList');
        listEl.innerHTML = '<div class="py-4 text-center text-xs text-gray-400">Загрузка...</div>';
        Shared.$('#infoModal').classList.add('visible');

        try {
            const res = await Shared.apiFetch(`/api/chats/${c.idChat}/members`);
            const members = await res.json();
            listEl.innerHTML = '';
            members.forEach(m => {
                const row = document.createElement('div');
                row.className = 'flex items-center justify-between py-2 border-b border-gray-100 last:border-0 text-sm';
                const tag = m.role === 'teacher' ? 'Преподаватель' : (m.studyGroup || m.login);
                row.innerHTML = `
                    <div class="min-w-0">
                        <div class="font-medium text-text-main truncate">${Shared.escapeHtml(m.fullName || m.login)}</div>
                        <div class="text-xs text-gray-400">${Shared.escapeHtml(tag)}</div>
                    </div>
                `;
                listEl.appendChild(row);
            });
        } catch {
            listEl.innerHTML = '<div class="py-4 text-center text-xs text-red-400">Ошибка загрузки</div>';
        }
    }

    Shared.$('#infoBtn').addEventListener('click', openInfoModal);
    Shared.$('#chatInfoTrigger').addEventListener('click', openInfoModal);
    Shared.$('#closeModal').addEventListener('click', () => Shared.$('#infoModal').classList.remove('visible'));
    Shared.$('#closeModalBtn').addEventListener('click', () => Shared.$('#infoModal').classList.remove('visible'));
    Shared.$('#infoModal').addEventListener('click', e => {
        if (e.target === Shared.$('#infoModal')) Shared.$('#infoModal').classList.remove('visible');
    });

    // ========== СТАРТ ==========
    await Shared.initSharedChat(user);
    const saved = parseInt(localStorage.getItem('activeChatId') || '0', 10);
    if (saved && Shared.chatState.chats.some(c => c.idChat === saved)) {
        await Shared.selectChat(saved);
    } else if (Shared.chatState.chats.length) {
        await Shared.selectChat(Shared.chatState.chats[0].idChat);
    } else {
        Shared.clearActiveChat();
    }
})();
