import { requireRole } from './auth.js';
import * as Shared from './shared.js';

(async function() {
    'use strict';

    const user = await requireRole('teacher');
    if (!user) return;

    // Профиль внизу сайдбара
    const nameEl = Shared.$('#currentUserName');
    const metaEl = Shared.$('#currentUserMeta');
    const avEl = Shared.$('#userAvatarInitials');
    if (nameEl) nameEl.textContent = user.fullName || user.login;
    if (metaEl) metaEl.textContent = `Преподаватель • ${user.login}`;
    if (avEl) avEl.textContent = Shared.getInitials(user.fullName || user.login);

    let studyGroupsCache = null;

    // ========== ВИДЕО- И ГОЛОСОВЫЕ ЗВОНКИ (ИНИЦИАЦИЯ ПРЕПОДАВАТЕЛЕМ) ==========
    const videoBtn = Shared.$('#videoBtn');
    const audioCallBtn = Shared.$('#audioCallBtn');

    function styleCallButton(btn, isActive, activeTitle, defaultTitle) {
        if (!btn) return;
        btn.style.backgroundColor = '';
        btn.style.color = '';
        btn.style.borderColor = '';
        if (isActive) {
            btn.className = 'w-[34px] h-[34px] rounded-full flex items-center justify-center cursor-pointer text-xl transition-colors duration-200 shadow-md';
            btn.style.backgroundColor = '#22c55e';
            btn.style.borderColor = '#16a34a';
            btn.style.color = '#ffffff';
            btn.title = activeTitle;
        } else {
            btn.className = 'w-[34px] h-[34px] rounded-full flex items-center justify-center cursor-pointer text-xl bg-white/60 border border-[rgba(30,41,59,0.15)] text-[#1e293b] transition-all duration-200 hover:scale-110 hover:bg-white/90';
            btn.title = defaultTitle;
        }
    }

    function updateTeacherCallBtns() {
        const chat = Shared.chatState.chats.find(c => c.idChat === Shared.chatState.activeChatId);
        const active = !!(chat && chat.hasActiveCall);
        const mode = chat?.activeCallMode || null;

        styleCallButton(videoBtn, active && mode !== 'audio', 'Вернуться в активный видеозвонок', 'Начать видеозвонок');
        styleCallButton(audioCallBtn, active && mode === 'audio', 'Вернуться в активный голосовой вызов', 'Начать голосовой вызов');
    }

    videoBtn?.addEventListener('click', () => {
        const chatId = Shared.chatState.activeChatId;
        if (chatId) Shared.startCallForChat(chatId, 'video');
    });

    audioCallBtn?.addEventListener('click', () => {
        const chatId = Shared.chatState.activeChatId;
        if (chatId) Shared.startCallForChat(chatId, 'audio');
    });

    Shared.$('#endActiveCallBtn')?.addEventListener('click', async () => {
        const chatId = Shared.chatState.activeChatId;
        if (!chatId) return;
        try {
            const res = await Shared.apiFetch(`/api/chats/${chatId}/call/end`, { method: 'POST' });
            if (res.ok) Shared.showToast('Звонок завершён', 'info');
        } catch {}
    });

    Shared.setOnChatSelected((chat) => {
        Shared.$('#chatFooter').classList.remove('hidden');
        Shared.$('#chatFooter').classList.add('flex');
        Shared.$('#accessToggle').checked = chat.isOpen;
        Shared.$('#accessLabel').textContent = chat.isOpen
            ? 'Студенты могут отправлять сообщения'
            : 'Режим «Только для чтения»: студенты не могут писать';
        updateTeacherCallBtns();
    });

    Shared.setOnCallStatusChanged(() => updateTeacherCallBtns());

    // ========== УЧЕБНЫЕ ГРУППЫ ==========
    async function fetchStudyGroups(forceReload) {
        if (!forceReload && studyGroupsCache) return studyGroupsCache;
        try {
            const res = await Shared.apiFetch('/api/study-groups');
            studyGroupsCache = res.ok ? await res.json() : [];
        } catch {
            studyGroupsCache = [];
        }
        return studyGroupsCache;
    }

    function renderGroupsPicker(wrapEl, infoEl, groups, checkedSet) {
        if (!wrapEl) return;
        if (!groups.length) {
            wrapEl.innerHTML = '<div class="p-4 text-center text-sm text-gray-400">Учебных групп не найдено.</div>';
            if (infoEl) infoEl.textContent = '';
            return;
        }
        wrapEl.innerHTML = '';
        groups.forEach(g => {
            const checked = checkedSet && checkedSet.has(g.name);
            const label = document.createElement('label');
            label.className = 'pick-row';
            const cb = document.createElement('input');
            cb.type = 'checkbox';
            cb.className = 'group-pick-checkbox';
            cb.value = g.name;
            cb.dataset.count = g.studentsCount;
            cb.checked = !!checked;

            const textWrap = document.createElement('div');
            textWrap.className = 'flex-1 min-w-0';

            const nameDiv = document.createElement('div');
            nameDiv.className = 'text-sm font-medium text-gray-800 truncate';
            nameDiv.textContent = g.name;

            const countDiv = document.createElement('div');
            countDiv.className = 'text-xs text-gray-500';
            countDiv.textContent = g.studentsCount + ' ' + Shared.plural(g.studentsCount, 'студент', 'студента', 'студентов');

            textWrap.appendChild(nameDiv);
            textWrap.appendChild(countDiv);
            label.appendChild(cb);
            label.appendChild(textWrap);
            wrapEl.appendChild(label);
        });
        wrapEl.querySelectorAll('.group-pick-checkbox').forEach(cb => {
            cb.addEventListener('change', () => updateGroupsInfo(wrapEl, infoEl));
        });
        updateGroupsInfo(wrapEl, infoEl);
    }

    function updateGroupsInfo(wrapEl, infoEl) {
        if (!infoEl) return;
        const checked = wrapEl.querySelectorAll('.group-pick-checkbox:checked');
        let total = 0;
        checked.forEach(cb => total += parseInt(cb.dataset.count || '0', 10));
        infoEl.textContent = checked.length === 0
            ? 'Ни одна группа не выбрана.'
            : 'Выбрано групп: ' + checked.length + '. Будет добавлено студентов: ' + total + '.';
    }

    function collectCheckedGroups(wrapEl) {
        return Array.from(wrapEl.querySelectorAll('.group-pick-checkbox:checked')).map(cb => cb.value);
    }

    // ========== МЕНЮ НАСТРОЕК ==========
    const settingsBtn = Shared.$('#settingsBtn');
    const settingsMenu = Shared.$('#settingsMenu');

    const toggleMenu = force => {
        const open = typeof force === 'boolean' ? force : settingsMenu.classList.contains('hidden');
        settingsMenu.classList.toggle('hidden', !open);
    };

    settingsBtn?.addEventListener('click', e => { e.stopPropagation(); toggleMenu(); });
    settingsMenu?.addEventListener('click', e => e.stopPropagation());
    document.addEventListener('click', () => toggleMenu(false));

    Shared.$('#accessToggle').addEventListener('change', async function() {
        const id = Shared.chatState.activeChatId;
        if (!id) return;
        try {
            const res = await Shared.apiFetch(`/api/chats/${id}`, {
                method: 'PUT',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ isOpen: this.checked })
            });
            if (res.ok) {
                const c = Shared.chatState.chats.find(x => x.idChat === id);
                if (c) c.isOpen = this.checked;
                Shared.$('#accessLabel').textContent = this.checked
                    ? 'Студенты могут отправлять сообщения'
                    : 'Режим «Только для чтения»: студенты не могут писать';
                Shared.showToast(this.checked ? 'Студентам разрешено писать' : 'Включён режим «Только для чтения»', 'info');
            }
        } catch {}
    });

    Shared.$('#renameChatBtn')?.addEventListener('click', async () => {
        toggleMenu(false);
        const id = Shared.chatState.activeChatId;
        const chat = Shared.chatState.chats.find(c => c.idChat === id);
        if (!chat) return;
        const newTitle = prompt('Новое название чата:', chat.title);
        if (!newTitle || !newTitle.trim() || newTitle.trim() === chat.title) return;
        try {
            const res = await Shared.apiFetch(`/api/chats/${id}`, {
                method: 'PUT',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ title: newTitle.trim() })
            });
            if (res.ok) {
                await Shared.refreshChats();
                Shared.showToast('Название чата обновлено', 'success');
            } else {
                const err = await res.json().catch(() => ({}));
                Shared.showToast(err.error || 'Не удалось переименовать чат', 'error');
            }
        } catch {}
    });

    Shared.$('#deleteChatBtn')?.addEventListener('click', async () => {
        toggleMenu(false);
        const id = Shared.chatState.activeChatId;
        const chat = Shared.chatState.chats.find(c => c.idChat === id);
        if (!chat) return;
        if (!confirm(`Удалить чат «${chat.title}» и всю его историю сообщений?`)) return;
        try {
            const res = await Shared.apiFetch(`/api/chats/${id}`, { method: 'DELETE' });
            if (res.ok) {
                Shared.clearActiveChat();
                await Shared.refreshChats();
                Shared.showToast('Чат удалён', 'info');
            }
        } catch {}
    });

    // ========== СОЗДАНИЕ ЧАТА ==========
    const createModal = Shared.$('#createModal');
    const createGroupsEl = Shared.$('#createGroupsPicker');
    const createInfoEl = Shared.$('#createGroupsInfo');

    async function openCreateModal() {
        Shared.$('#newGroupName').value = '';
        Shared.$('#newGroupAccess').checked = true;
        Shared.$('#newGroupAccessLabel').textContent = 'Студенты смогут отправлять сообщения';
        createGroupsEl.innerHTML = '<div class="p-4 text-center text-sm text-gray-400">Загрузка...</div>';
        createModal.classList.add('visible');

        const groups = await fetchStudyGroups(true);
        renderGroupsPicker(createGroupsEl, createInfoEl, groups, null);
        setTimeout(() => Shared.$('#newGroupName').focus(), 50);
    }
    const closeCreateModalFn = () => createModal.classList.remove('visible');

    Shared.$('#createGroupBtn').addEventListener('click', openCreateModal);
    Shared.$('#closeCreateModal').addEventListener('click', closeCreateModalFn);
    createModal.addEventListener('click', e => { if (e.target === createModal) closeCreateModalFn(); });

    Shared.$('#newGroupAccess').addEventListener('change', function() {
        Shared.$('#newGroupAccessLabel').textContent = this.checked
            ? 'Студенты смогут отправлять сообщения'
            : 'Студенты не смогут отправлять сообщения';
    });

    Shared.$('#refreshCreateGroupsBtn').addEventListener('click', async () => {
        const prev = new Set(collectCheckedGroups(createGroupsEl));
        createGroupsEl.innerHTML = '<div class="p-4 text-center text-sm text-gray-400">Загрузка...</div>';
        const groups = await fetchStudyGroups(true);
        renderGroupsPicker(createGroupsEl, createInfoEl, groups, prev);
    });

    Shared.$('#createGroupSubmit').addEventListener('click', async () => {
        const title = Shared.$('#newGroupName').value.trim();
        if (!title || title.length < 2) { Shared.$('#newGroupName').focus(); Shared.showToast('Название минимум 2 символа.'); return; }
        if (title.length > 100) { Shared.$('#newGroupName').focus(); Shared.showToast('Название максимум 100 символов.'); return; }

        const groupNames = collectCheckedGroups(createGroupsEl);
        if (groupNames.length === 0) {
            Shared.showToast('Выберите хотя бы одну учебную группу.');
            return;
        }

        try {
            const res = await Shared.apiFetch('/api/chats', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ title, idOwner: user.idUser, isOpen: Shared.$('#newGroupAccess').checked, groupNames })
            });
            if (!res.ok) {
                const err = await res.json().catch(() => ({}));
                Shared.showToast(err.error || 'Не удалось создать чат');
                return;
            }
            const created = await res.json();
            closeCreateModalFn();
            await Shared.refreshChats();
            Shared.selectChat(created.idChat);
            Shared.showToast(`Чат создан (добавлено студентов: ${created.addedStudents})`, 'success');
        } catch {}
    });

    // ========== ДОБАВЛЕНИЕ ГРУПП В ЧАТ ==========
    const addGroupsModal = Shared.$('#addGroupsModal');
    const addGroupsEl = Shared.$('#addGroupsPicker');
    const addGroupsInfoEl = Shared.$('#addGroupsInfo');

    async function openAddGroupsModal() {
        const id = Shared.chatState.activeChatId;
        const chat = Shared.chatState.chats.find(x => x.idChat === id);
        if (!chat) return;

        Shared.$('#addGroupsChatName').textContent = chat.title;
        addGroupsEl.innerHTML = '<div class="p-4 text-center text-sm text-gray-400">Загрузка...</div>';
        addGroupsModal.classList.add('visible');

        const groups = await fetchStudyGroups(true);
        renderGroupsPicker(addGroupsEl, addGroupsInfoEl, groups, null);
    }
    const closeAddGroupsModalFn = () => addGroupsModal.classList.remove('visible');

    Shared.$('#addStudentsFromGroupsBtn').addEventListener('click', () => { toggleMenu(false); openAddGroupsModal(); });
    Shared.$('#closeAddGroupsModal').addEventListener('click', closeAddGroupsModalFn);
    addGroupsModal.addEventListener('click', e => { if (e.target === addGroupsModal) closeAddGroupsModalFn(); });

    Shared.$('#refreshAddGroupsBtn').addEventListener('click', async () => {
        const prev = new Set(collectCheckedGroups(addGroupsEl));
        addGroupsEl.innerHTML = '<div class="p-4 text-center text-sm text-gray-400">Загрузка...</div>';
        const groups = await fetchStudyGroups(true);
        renderGroupsPicker(addGroupsEl, addGroupsInfoEl, groups, prev);
    });

    Shared.$('#addGroupsSubmit').addEventListener('click', async () => {
        const id = Shared.chatState.activeChatId;
        if (!id) return;
        const groupNames = collectCheckedGroups(addGroupsEl);
        if (groupNames.length === 0) { Shared.showToast('Выберите хотя бы одну группу'); return; }

        try {
            const res = await Shared.apiFetch(`/api/chats/${id}/study-groups`, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ groupNames })
            });
            if (!res.ok) { Shared.showToast('Не удалось добавить группы'); return; }
            const result = await res.json();
            closeAddGroupsModalFn();
            await Shared.refreshChats();
            Shared.showToast('Добавлено студентов: ' + result.added, 'success');
        } catch {}
    });

    // ========== ИНФО И УЧАСТНИКИ МОДАЛ ==========
    async function openChatInfoModal() {
        const id = Shared.chatState.activeChatId;
        const c = Shared.chatState.chats.find(x => x.idChat === id);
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
            const groupSet = new Set();
            members.forEach(m => { if (m.studyGroup) groupSet.add(m.studyGroup); });
            Shared.$('#modalGroups').textContent = groupSet.size ? Array.from(groupSet).sort().join(', ') : 'нет';
            Shared.$('#modalMembers').textContent = String(members.length);

            listEl.innerHTML = '';
            members.forEach(m => {
                const row = document.createElement('div');
                row.className = 'flex items-center justify-between py-2 border-b border-gray-100 last:border-0 text-sm';
                const tag = m.role === 'teacher' ? 'Преподаватель' : (m.studyGroup || m.login);
                row.innerHTML = `
                    <div class="min-w-0 pr-2">
                        <div class="font-medium text-text-main truncate">${Shared.escapeHtml(m.fullName || m.login)}</div>
                        <div class="text-xs text-gray-400">${Shared.escapeHtml(tag)}</div>
                    </div>
                `;
                if (!m.isOwner && m.idUser !== user.idUser) {
                    const rm = document.createElement('button');
                    rm.type = 'button';
                    rm.className = 'text-xs text-red-500 hover:underline shrink-0 bg-transparent border-none cursor-pointer';
                    rm.textContent = 'Исключить';
                    rm.addEventListener('click', async () => {
                        if (!confirm(`Исключить ${m.fullName || m.login} из чата?`)) return;
                        const r = await Shared.apiFetch(`/api/chats/${c.idChat}/members/${m.idUser}`, { method: 'DELETE' });
                        if (r.ok) {
                            await Shared.refreshChats();
                            openChatInfoModal();
                        }
                    });
                    row.appendChild(rm);
                }
                listEl.appendChild(row);
            });
        } catch {
            Shared.$('#modalGroups').textContent = '—';
            listEl.innerHTML = '<div class="py-4 text-center text-xs text-red-400">Ошибка загрузки</div>';
        }
    }

    Shared.$('#chatInfoTrigger').addEventListener('click', openChatInfoModal);
    Shared.$('#menuInfoBtn').addEventListener('click', () => { toggleMenu(false); openChatInfoModal(); });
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
