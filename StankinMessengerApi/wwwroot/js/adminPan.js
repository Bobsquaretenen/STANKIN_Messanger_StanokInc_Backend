import { requireRole, apiFetch, clearSession } from './auth.js';

(async function() {
    'use strict';

    const user = await requireRole('admin');
    if (!user) return;

    const $ = s => document.querySelector(s);
    const escapeHtml = s => String(s ?? '')
        .replace(/&/g, '&amp;').replace(/</g, '&lt;')
        .replace(/>/g, '&gt;').replace(/"/g, '&quot;');

    const nameEl = $('#adminDisplayName');
    if (nameEl) nameEl.textContent = user.fullName || user.login;

    let teachersData = [];
    let groupsData = [];
    let currentGroupName = null;
    let recentActions = [];

    let selectedStudentId = null;
    let selectedStudentLogin = null;
    let passwordsToDownload = [];
    let selectedTeacherId = null;
    let selectedTeacherName = null;

    function generateRandomPassword() {
        const chars = 'abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789';
        let pass = '';
        for (let i = 0; i < 8; i++) pass += chars.charAt(Math.floor(Math.random() * chars.length));
        return pass;
    }

    function formatDateTime(iso) {
        if (!iso) return '';
        const d = new Date(iso);
        if (Number.isNaN(d.getTime())) return '';
        return d.toLocaleString('ru-RU', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' });
    }

    function plural(n, one, few, many) {
        const m10 = n % 10, m100 = n % 100;
        if (m10 === 1 && m100 !== 11) return one;
        if (m10 >= 2 && m10 <= 4 && (m100 < 10 || m100 >= 20)) return few;
        return many;
    }

    function showToast(message, type = 'info') {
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
        }, 3000);
    }

    // ========== МОДАЛКА СГЕНЕРИРОВАННЫХ ПАРОЛЕЙ ==========
    function showGeneratedPasswordsModal(data) {
        passwordsToDownload = data;
        const listEl = $('#generatedPasswordsList');
        listEl.innerHTML = data.map(item =>
            `<div>${escapeHtml(item.login)} — <strong>${escapeHtml(item.password)}</strong></div>`
        ).join('');
        $('#generatedPasswordsModal').classList.add('visible');
    }

    window.closeGeneratedPasswordsModal = () => {
        $('#generatedPasswordsModal').classList.remove('visible');
        passwordsToDownload = [];
    };

    window.downloadPasswords = (format) => {
        if (!passwordsToDownload.length) return;
        let content = '';
        let mimeType = 'text/plain;charset=utf-8;';
        let filename = 'passwords.txt';

        if (format === 'csv') {
            content = 'Логин,Пароль\n' + passwordsToDownload.map(i => `${i.login},${i.password}`).join('\n');
            mimeType = 'text/csv;charset=utf-8;';
            filename = 'passwords.csv';
        } else {
            content = passwordsToDownload.map(i => `${i.login} - ${i.password}`).join('\n');
        }

        const blob = new Blob(['\uFEFF' + content], { type: mimeType });
        const link = document.createElement('a');
        link.href = URL.createObjectURL(blob);
        link.download = filename;
        link.click();
        URL.revokeObjectURL(link.href);
    };

    // ========== ПЕРСИСТЕНТНЫЙ ЖУРНАЛ ПОСЛЕДНИХ ДЕЙСТВИЙ (ИЗ POSTGRESQL) ==========
    async function loadRecentActions() {
        try {
            const res = await apiFetch('/api/admin/activity?limit=25');
            if (res.ok) recentActions = await res.json();
        } catch {}
        renderRecentActions();
    }

    function renderRecentActions() {
        const wrap = $('#recent-actions');
        if (!wrap) return;
        if (!recentActions.length) {
            wrap.innerHTML = '<div class="text-xs text-gray-400 px-1">Пока нет действий</div>';
            return;
        }
        const icons = {
            add: { sym: '+', cls: 'text-green-600 font-bold' },
            edit: { sym: '✎', cls: 'text-blue-600' },
            delete: { sym: '−', cls: 'text-red-500 font-bold' }
        };
        wrap.innerHTML = '';
        recentActions.forEach(a => {
            const ic = icons[a.type] || icons.edit;
            const container = document.createElement('div');
            container.className = 'flex items-start gap-2 pb-2 border-b border-white/40 last:border-0';

            const iconSpan = document.createElement('span');
            iconSpan.className = ic.cls + ' mt-0.5 text-base leading-none shrink-0';
            iconSpan.textContent = ic.sym;

            const textWrap = document.createElement('div');
            textWrap.className = 'min-w-0 flex-1';

            const titleP = document.createElement('p');
            titleP.className = 'font-medium text-gray-800 truncate text-xs';
            titleP.textContent = a.title;
            textWrap.appendChild(titleP);

            if (a.subtitle) {
                const subP = document.createElement('p');
                subP.className = 'text-gray-500 text-xs truncate';
                subP.textContent = a.subtitle;
                textWrap.appendChild(subP);
            }

            if (a.createdAt) {
                const timeP = document.createElement('p');
                timeP.className = 'text-gray-400 text-[11px]';
                timeP.textContent = formatDateTime(a.createdAt);
                textWrap.appendChild(timeP);
            }

            container.appendChild(iconSpan);
            container.appendChild(textWrap);
            wrap.appendChild(container);
        });
    }

    // ========== ВКЛАДКИ ==========
    window.switchTab = function(tabId) {
        document.querySelectorAll('.tab-content').forEach(el => {
            el.classList.add('hidden'); el.classList.remove('block');
        });
        const target = document.getElementById('tab-' + tabId);
        if (target) { target.classList.remove('hidden'); target.classList.add('block'); }

        document.querySelectorAll('.tab-btn').forEach(btn => {
            btn.classList.remove('bg-primary', 'text-white', 'shadow-md');
            btn.classList.add('text-gray-700', 'hover:bg-white/50');
        });
        const active = document.getElementById('btn-' + tabId);
        if (active) {
            active.classList.remove('text-gray-700', 'hover:bg-white/50');
            active.classList.add('bg-primary', 'text-white', 'shadow-md');
        }

        if (tabId === 'groups') renderGroupsTable();
        if (tabId === 'users') renderTeachersTable();
        if (tabId === 'dashboard') loadStats();
    };

    // ========== ДАШБОРД ==========
    async function loadStats() {
        try {
            const res = await apiFetch('/api/admin/stats');
            if (!res.ok) return;
            const s = await res.json();
            $('#stat-students').textContent = s.students;
            $('#stat-groups').textContent = s.chats ?? s.groups;
            const sgEl = $('#stat-study-groups');
            if (sgEl) sgEl.textContent = s.studyGroups ?? 0;
            $('#stat-teachers').textContent = s.teachers;
        } catch {}
    }

    // ========== УЧЕБНЫЕ ГРУППЫ ==========
    async function loadStudyGroups() {
        try {
            const res = await apiFetch('/api/admin/study-groups');
            groupsData = res.ok ? await res.json() : [];
        } catch { groupsData = []; }
    }

    function renderGroupsTable() {
        const tbody = $('#groups-table-body');
        const count = $('#groups-count');
        tbody.innerHTML = '';

        const q = ($('#group-search').value || '').toLowerCase();
        const filtered = groupsData.filter(g => !q || g.name.toLowerCase().includes(q));

        if (!filtered.length) {
            tbody.innerHTML = '<tr><td colspan="3" class="p-6 text-center text-gray-400 text-sm">Групп нет</td></tr>';
        } else {
            filtered.forEach(g => {
                const tr = document.createElement('tr');
                tr.className = 'border-b border-white/30 hover:bg-white/40 transition-colors cursor-pointer';

                const td1 = document.createElement('td');
                td1.className = 'p-4 font-medium text-primary';
                td1.textContent = g.name;

                const td2 = document.createElement('td');
                td2.className = 'p-4 text-green-700 text-center';
                td2.textContent = g.studentsCount + ' ' + plural(g.studentsCount, 'студент', 'студента', 'студентов');

                const td3 = document.createElement('td');
                td3.className = 'p-4 text-center';

                const delBtn = document.createElement('button');
                delBtn.type = 'button';
                delBtn.className = 'text-red-500 hover:text-red-700 text-sm font-medium transition-colors';
                delBtn.innerHTML = '<i class="ph ph-trash text-lg align-middle mr-1"></i> Удалить';
                delBtn.addEventListener('click', (e) => {
                    e.stopPropagation();
                    deleteGroupByName(g.name);
                });
                td3.appendChild(delBtn);

                tr.appendChild(td1);
                tr.appendChild(td2);
                tr.appendChild(td3);
                tr.addEventListener('click', () => openGroupEdit(g.name));
                tbody.appendChild(tr);
            });
        }
        count.textContent = filtered.length + ' ' + plural(filtered.length, 'группа', 'группы', 'групп');
    }

    async function openGroupEdit(name) {
        currentGroupName = name;
        $('#edit-group-name').textContent = name;
        $('#edit-group-input').value = name;
        $('#edit-group-input').classList.remove('input-error');
        const ge = $('#editGroupError');
        if (ge) { ge.classList.add('hidden'); ge.textContent = ''; }

        let students = [];
        try {
            const res = await apiFetch('/api/admin/study-groups/' + encodeURIComponent(name) + '/students');
            if (res.ok) students = await res.json();
        } catch {}

        const tbody = $('#students-table-body');
        tbody.innerHTML = '';

        if (!students.length) {
            tbody.innerHTML = '<tr><td colspan="4" class="p-6 text-center text-gray-400 text-sm">В группе нет студентов</td></tr>';
        } else {
            students.forEach(s => {
                const tr = document.createElement('tr');
                tr.className = 'border-b border-white/30 hover:bg-white/40 transition-colors';
                tr.innerHTML =
                    '<td class="p-4 font-medium text-gray-800"></td>' +
                    '<td class="p-4 text-gray-600 text-center"></td>' +
                    '<td class="p-4 text-gray-600 text-center"></td>' +
                    '<td class="p-4 flex items-center justify-center gap-4"></td>';

                const cells = tr.querySelectorAll('td');
                cells[0].textContent = s.fullName || '—';
                cells[1].textContent = s.login || '—';

                const resetBtn = document.createElement('button');
                resetBtn.type = 'button';
                resetBtn.className = 'text-primary hover:text-primary-hover text-xs font-medium border border-primary/30 rounded px-2 py-1';
                resetBtn.textContent = 'Сбросить';
                resetBtn.addEventListener('click', () => {
                    selectedStudentId = s.idUser;
                    selectedStudentLogin = s.login;
                    $('#resetStudentName').textContent = s.fullName || s.login;
                    $('#resetStudentPasswordModal').classList.add('visible');
                });
                cells[2].appendChild(resetBtn);

                const editBtn = document.createElement('button');
                editBtn.type = 'button';
                editBtn.className = 'text-primary hover:text-primary-hover text-sm font-medium transition-colors flex items-center gap-1';
                editBtn.innerHTML = '<i class="ph ph-pencil-simple text-lg"></i> Редактировать';
                editBtn.addEventListener('click', () => openEditUserModal(s.idUser, 'student', s.fullName, s.login, currentGroupName));
                cells[3].appendChild(editBtn);

                const delBtn = document.createElement('button');
                delBtn.type = 'button';
                delBtn.className = 'text-red-500 hover:text-red-700 text-sm font-medium transition-colors flex items-center gap-1';
                delBtn.innerHTML = '<i class="ph ph-trash text-lg"></i> Удалить';
                delBtn.addEventListener('click', () => removeStudent(s.idUser, s.fullName));
                cells[3].appendChild(delBtn);

                tbody.appendChild(tr);
            });
        }

        $('#students-count').textContent = students.length + ' ' + plural(students.length, 'студент', 'студента', 'студентов');
        switchTab('edit-group');
    }

    async function removeStudent(idUser) {
        if (!confirm('Удалить студента из системы?')) return;
        try {
            const res = await apiFetch('/api/admin/users/' + idUser, { method: 'DELETE' });
            if (!res.ok) {
                showToast('Не удалось удалить студента', 'error');
                return;
            }
            await Promise.all([loadStudyGroups(), loadStats(), loadRecentActions()]);
            if (currentGroupName) openGroupEdit(currentGroupName);
            showToast('Студент удалён', 'info');
        } catch {
            showToast('Ошибка соединения', 'error');
        }
    }

    async function deleteGroupByName(groupName) {
        if (!confirm(`Удалить группу «${groupName}» и всех её студентов? Это действие нельзя отменить.`)) return;
        try {
            const res = await apiFetch('/api/admin/study-groups/' + encodeURIComponent(groupName), { method: 'DELETE' });
            if (!res.ok) {
                const err = await res.json().catch(() => ({}));
                showToast(err.error || 'Не удалось удалить группу', 'error');
                return;
            }
            showToast('Группа удалена', 'info');
            currentGroupName = null;
            await Promise.all([loadStudyGroups(), loadStats(), loadRecentActions()]);
            switchTab('groups');
        } catch {
            showToast('Ошибка соединения', 'error');
        }
    }

    window.deleteCurrentGroup = () => {
        if (currentGroupName) deleteGroupByName(currentGroupName);
    };

    window.renameCurrentGroup = async () => {
        const inputEl = $('#edit-group-input');
        const errorEl = $('#editGroupError');
        const newName = inputEl.value.trim().toUpperCase();

        inputEl.classList.remove('input-error');
        if (errorEl) { errorEl.classList.add('hidden'); errorEl.textContent = ''; }

        const showGrpErr = (msg) => {
            inputEl.classList.add('input-error');
            if (errorEl) { errorEl.textContent = msg; errorEl.classList.remove('hidden'); }
            else showToast(msg, 'error');
        };

        if (!newName) { showGrpErr('Название группы не может быть пустым.'); return false; }
        if (!currentGroupName || newName === currentGroupName) return true;
        if (!/^[А-ЯЁ]{3}-[0-9]{2}-[0-9]{2}$/.test(newName)) {
            showGrpErr('Неверный формат. Группа должна быть в формате: ИДБ-24-18');
            return false;
        }
        try {
            const res = await apiFetch('/api/admin/study-groups/' + encodeURIComponent(currentGroupName), {
                method: 'PUT',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ newName })
            });
            if (!res.ok) {
                const err = await res.json().catch(() => ({}));
                showGrpErr(err.error || 'Не удалось переименовать группу');
                return false;
            }
            currentGroupName = newName;
            await Promise.all([loadStudyGroups(), loadRecentActions()]);
            openGroupEdit(newName);
            showToast(`Группа переименована в ${newName}`, 'success');
            return true;
        } catch {
            showGrpErr('Ошибка соединения с сервером.');
            return false;
        }
    };

    window.saveAndReturn = async () => {
        const newName = $('#edit-group-input').value.trim().toUpperCase();
        if (currentGroupName && newName !== currentGroupName) {
            const ok = await window.renameCurrentGroup();
            if (!ok) return;
        }
        await loadStudyGroups();
        switchTab('groups');
    };

    // ========== ДОБАВЛЕНИЕ СТУДЕНТА ВРУЧНУЮ ==========
    function openAddStudentModal(prefillGroup = '') {
        $('#studentName').value = '';
        $('#studentLogin').value = '';
        $('#studentGroup').value = prefillGroup;
        $('#studentPassword').value = '';
        $('#addStudentError').classList.add('hidden');
        $('#addStudentModal').classList.add('visible');
        setTimeout(() => $('#studentName').focus(), 50);
    }

    $('#addStudentBtn')?.addEventListener('click', () => openAddStudentModal(''));
    $('#addStudentToCurrentGroupBtn')?.addEventListener('click', () => openAddStudentModal(currentGroupName || ''));
    window.closeAddStudentModal = () => $('#addStudentModal').classList.remove('visible');

    window.submitAddStudent = async () => {
        const fullName = $('#studentName').value.trim();
        const login = $('#studentLogin').value.trim();
        const studyGroup = $('#studentGroup').value.trim().toUpperCase();
        const manualPass = $('#studentPassword').value.trim();
        const errEl = $('#addStudentError');
        errEl.classList.add('hidden');

        const showErr = (m) => { errEl.textContent = m; errEl.classList.remove('hidden'); };

        if (!fullName) return showErr('Укажите ФИО студента.');
        if (!/^[a-zA-Z0-9]{3,20}$/.test(login)) return showErr('Номер студенческого: 3–20 символов (цифры/латиница).');
        if (!/^[А-ЯЁ]{3}-[0-9]{2}-[0-9]{2}$/.test(studyGroup)) return showErr('Группа должна быть в формате ИДБ-24-18.');

        const password = manualPass || generateRandomPassword();
        try {
            const res = await apiFetch('/api/admin/users', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ login, password, fullName, studyGroup, role: 'student' })
            });
            if (!res.ok) {
                const err = await res.json().catch(() => ({}));
                return showErr(err.error || 'Не удалось создать студента.');
            }
            closeAddStudentModal();
            await Promise.all([loadStudyGroups(), loadStats(), loadRecentActions()]);
            if (currentGroupName === studyGroup) openGroupEdit(studyGroup);
            else renderGroupsTable();

            if (!manualPass) {
                showGeneratedPasswordsModal([{ login, password }]);
            } else {
                showToast('Студент добавлен', 'success');
            }
        } catch {
            showErr('Ошибка соединения с сервером.');
        }
    };

    // ========== ПРЕПОДАВАТЕЛИ ==========
    async function loadTeachers() {
        try {
            const res = await apiFetch('/api/admin/users?role=teacher');
            teachersData = res.ok ? await res.json() : [];
        } catch { teachersData = []; }
    }

    function renderTeachersTable() {
        const tbody = $('#teachers-table-body');
        const count = $('#teachers-count');
        if (!tbody) return;
        tbody.innerHTML = '';

        const q = ($('#teacher-search').value || '').toLowerCase();
        const filtered = teachersData.filter(t => {
            if (!q) return true;
            return (t.fullName || '').toLowerCase().includes(q) || (t.login || '').toLowerCase().includes(q);
        });

        if (!filtered.length) {
            tbody.innerHTML = '<tr><td colspan="4" class="p-6 text-center text-gray-400 text-sm">Преподаватели не найдены</td></tr>';
        } else {
            filtered.forEach(t => {
                const tr = document.createElement('tr');
                tr.className = 'border-b border-white/30 hover:bg-white/40 transition-colors';
                tr.innerHTML =
                    '<td class="p-4 font-medium text-gray-800"></td>' +
                    '<td class="p-4 text-gray-600 text-center"></td>' +
                    '<td class="p-4 text-gray-600 text-center"></td>' +
                    '<td class="p-4 flex items-center justify-center gap-4"></td>';

                const cells = tr.querySelectorAll('td');
                cells[0].textContent = t.fullName || '—';
                cells[1].textContent = t.login || '—';

                const changeBtn = document.createElement('button');
                changeBtn.type = 'button';
                changeBtn.className = 'text-primary hover:text-primary-hover text-xs font-medium border border-primary/30 rounded px-2 py-1';
                changeBtn.textContent = 'Изменить';
                changeBtn.addEventListener('click', () => {
                    selectedTeacherId = t.idUser;
                    selectedTeacherName = t.fullName || t.login;
                    $('#changePassTeacherName').textContent = selectedTeacherName;
                    $('#newTeacherPassword').value = '';
                    $('#changeTeacherPasswordModal').classList.add('visible');
                });
                cells[2].appendChild(changeBtn);

                const editBtn = document.createElement('button');
                editBtn.type = 'button';
                editBtn.className = 'text-primary hover:text-primary-hover text-sm font-medium transition-colors flex items-center gap-1';
                editBtn.innerHTML = '<i class="ph ph-pencil-simple text-lg"></i> Редактировать';
                editBtn.addEventListener('click', () => openEditUserModal(t.idUser, 'teacher', t.fullName, t.login, null));
                cells[3].appendChild(editBtn);

                const delBtn = document.createElement('button');
                delBtn.type = 'button';
                delBtn.className = 'text-red-500 hover:text-red-700 text-sm font-medium transition-colors flex items-center gap-1';
                delBtn.innerHTML = '<i class="ph ph-trash text-lg"></i> Удалить';
                delBtn.addEventListener('click', () => removeTeacher(t.idUser, t.fullName));
                cells[3].appendChild(delBtn);

                tbody.appendChild(tr);
            });
        }
        count.textContent = filtered.length + ' ' + plural(filtered.length, 'преподаватель', 'преподавателя', 'преподавателей');
    }

    async function removeTeacher(id, name) {
        if (!confirm('Удалить преподавателя «' + (name || '') + '»?')) return;
        try {
            const res = await apiFetch('/api/admin/users/' + id, { method: 'DELETE' });
            if (!res.ok) { showToast('Не удалось удалить преподавателя', 'error'); return; }
            await Promise.all([loadTeachers(), loadStats(), loadRecentActions()]);
            renderTeachersTable();
            showToast('Преподаватель удалён', 'info');
        } catch {
            showToast('Ошибка соединения', 'error');
        }
    }

    // ========== ДОБАВИТЬ ПРЕПОДАВАТЕЛЯ ==========
    const showAddTeacherError = (m) => { const el = $('#addTeacherError'); el.textContent = m; el.classList.remove('hidden'); };
    const hideAddTeacherError = () => { const el = $('#addTeacherError'); el.textContent = ''; el.classList.add('hidden'); };

    $('#addTeacherBtn').addEventListener('click', () => {
        $('#teacherName').value = '';
        $('#teacherLogin').value = '';
        $('#teacherPassword').value = '';
        hideAddTeacherError();
        $('#addTeacherModal').classList.add('visible');
        setTimeout(() => $('#teacherName').focus(), 50);
    });
    window.closeAddTeacherModal = () => $('#addTeacherModal').classList.remove('visible');

    window.submitAddTeacher = async () => {
        const fullName = $('#teacherName').value.trim();
        const login = $('#teacherLogin').value.trim();
        const password = $('#teacherPassword').value.trim();
        hideAddTeacherError();

        if (!fullName || fullName.split(/\s+/).length < 2) return showAddTeacherError('Укажите минимум имя и фамилию.');
        if (!/^[a-zA-Z0-9]{3,20}$/.test(login)) return showAddTeacherError('Логин: 3–20 символов (латиница и цифры).');
        if (password.length < 4 || /\s/.test(password)) return showAddTeacherError('Пароль: минимум 4 символа без пробелов.');

        try {
            const res = await apiFetch('/api/admin/users', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ login, password, fullName, studyGroup: null, role: 'teacher' })
            });
            if (!res.ok) {
                const err = await res.json().catch(() => ({}));
                return showAddTeacherError(err.error || 'Не удалось добавить преподавателя.');
            }
            closeAddTeacherModal();
            await Promise.all([loadTeachers(), loadStats(), loadRecentActions()]);
            renderTeachersTable();
            showToast('Преподаватель добавлен', 'success');
        } catch {
            showAddTeacherError('Ошибка соединения с сервером.');
        }
    };

    // ========== ИМПОРТ ИЗ EXCEL / CSV ==========
    let parsedExcelData = [];

    window.closeImportGroupModal = () => {
        $('#importGroupModal').classList.remove('visible');
        $('#excelFileInput').value = '';
        $('#importPreview').classList.add('hidden');
        $('#importPreview').innerHTML = '';
        $('#importError').classList.add('hidden');
        $('#submitImportBtn').disabled = true;
        $('#submitImportBtn').textContent = 'Загрузить и создать';
        parsedExcelData = [];
    };

    $('#importGroupBtn')?.addEventListener('click', () => $('#importGroupModal').classList.add('visible'));

    $('#excelFileInput').addEventListener('change', async (e) => {
        const file = e.target.files?.[0];
        if (!file) return;

        const errorEl = $('#importError');
        const previewEl = $('#importPreview');
        const submitBtn = $('#submitImportBtn');
        errorEl.classList.add('hidden');
        previewEl.classList.add('hidden');
        submitBtn.disabled = true;
        parsedExcelData = [];

        try {
            const usersRes = await apiFetch('/api/admin/users');
            const allUsers = usersRes.ok ? await usersRes.json() : [];
            const existingLogins = new Set(allUsers.map(u => u.login.toLowerCase()));

            const data = await file.arrayBuffer();
            const workbook = XLSX.read(data);
            const worksheet = workbook.Sheets[workbook.SheetNames[0]];
            const json = XLSX.utils.sheet_to_json(worksheet);

            if (!json.length) throw new Error('Файл пуст.');

            const validUsers = [];
            const seenLogins = new Set();
            const errorMessages = [];

            json.forEach((row, index) => {
                const fullName = String(row['ФИО'] || row['ФИО '] || row['fullName'] || '').trim();
                const login = String(row['Номер студенческого'] || row['Студенческий'] || row['Студенческий билет'] || row['login'] || '').trim();
                const rawGroup = row['Группа'] || row['Учебная группа'] || row['studyGroup'] || '';

                if (!fullName || !login) {
                    errorMessages.push(`Строка ${index + 2}: Не указано ФИО или Номер студенческого`);
                    return;
                }
                if (!/^[А-Яа-яЁёA-Za-z\s\-]+$/.test(fullName)) {
                    errorMessages.push(`Строка ${index + 2}: ФИО "${fullName}" содержит недопустимые символы`);
                    return;
                }
                if (!/^[A-Za-z0-9]{3,20}$/.test(login)) {
                    errorMessages.push(`Строка ${index + 2}: Номер "${login}" должен содержать 3–20 цифр/латинских букв`);
                    return;
                }
                if (seenLogins.has(login.toLowerCase())) {
                    errorMessages.push(`Строка ${index + 2}: Дубликат номера "${login}" внутри файла`);
                    return;
                }
                if (existingLogins.has(login.toLowerCase())) {
                    errorMessages.push(`Строка ${index + 2}: Номер "${login}" уже занят в системе`);
                    return;
                }

                let cleanGroup = String(rawGroup).trim().toUpperCase() || null;
                if (cleanGroup && !/^[А-ЯЁ]{3}-[0-9]{2}-[0-9]{2}$/.test(cleanGroup)) {
                    errorMessages.push(`Строка ${index + 2}: Группа "${cleanGroup}" не соответствует формату (напр. ИДБ-24-18)`);
                    return;
                }

                seenLogins.add(login.toLowerCase());
                validUsers.push({
                    fullName,
                    login,
                    password: generateRandomPassword(),
                    studyGroup: cleanGroup,
                    role: 'student'
                });
            });

            parsedExcelData = validUsers;
            let previewHTML = `<div class="font-bold mb-1 text-green-700">Готово к импорту: ${validUsers.length} ${plural(validUsers.length, 'студент', 'студента', 'студентов')}.</div>`;

            if (errorMessages.length) {
                previewHTML += `<div class="text-red-500 mb-1 font-bold">Найдены ошибки (${errorMessages.length}):</div><ul class="list-disc pl-4 space-y-0.5 text-red-600 mb-2">`;
                errorMessages.slice(0, 10).forEach(msg => { previewHTML += `<li>${escapeHtml(msg)}</li>`; });
                if (errorMessages.length > 10) previewHTML += `<li>...и ещё ${errorMessages.length - 10}</li>`;
                previewHTML += '</ul>';
            }

            if (validUsers.length) {
                previewHTML += '<div class="text-gray-500 mt-2 border-t border-gray-200 pt-2">Предпросмотр:</div><ul class="list-disc pl-4 mt-1 space-y-0.5">';
                previewHTML += validUsers.slice(0, 6).map(u => `<li>${escapeHtml(u.fullName)} (${escapeHtml(u.login)}) — ${escapeHtml(u.studyGroup || 'Без группы')}</li>`).join('');
                if (validUsers.length > 6) previewHTML += `<li>...и ещё ${validUsers.length - 6}</li>`;
                previewHTML += '</ul>';
            }

            previewEl.innerHTML = previewHTML;
            previewEl.classList.remove('hidden');

            if (validUsers.length) {
                submitBtn.disabled = false;
                submitBtn.textContent = `Создать ${validUsers.length} ${plural(validUsers.length, 'студента', 'студентов', 'студентов')}`;
            }
        } catch (err) {
            errorEl.textContent = err.message || 'Ошибка при чтении файла.';
            errorEl.classList.remove('hidden');
        }
    });

    $('#submitImportBtn').addEventListener('click', async function() {
        if (!parsedExcelData.length) return;
        const btn = this;
        btn.disabled = true;
        btn.textContent = 'Импорт...';

        try {
            const res = await apiFetch('/api/admin/users/import', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ users: parsedExcelData })
            });
            const data = await res.json();
            closeImportGroupModal();

            if (data.created && data.created.length) {
                showGeneratedPasswordsModal(data.created);
                showToast(`Импортировано студентов: ${data.created.length}`, 'success');
            } else {
                showToast('Не удалось импортировать студентов', 'error');
            }

            await Promise.all([loadStudyGroups(), loadStats(), loadRecentActions()]);
            renderGroupsTable();
        } catch {
            showToast('Ошибка соединения с сервером', 'error');
        } finally {
            btn.disabled = false;
            btn.textContent = 'Загрузить и создать';
        }
    });

    // ========== ПАРОЛИ ==========
    window.closeChangeTeacherPasswordModal = () => $('#changeTeacherPasswordModal').classList.remove('visible');

    window.submitTeacherPasswordChange = async () => {
        const newPass = $('#newTeacherPassword').value.trim();
        if (newPass.length < 4) { showToast('Пароль должен быть не менее 4 символов', 'error'); return; }
        try {
            const res = await apiFetch(`/api/admin/users/${selectedTeacherId}/password`, {
                method: 'PUT',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ newPassword: newPass })
            });
            if (!res.ok) { showToast('Не удалось изменить пароль', 'error'); return; }
            closeChangeTeacherPasswordModal();
            showToast('Пароль успешно изменён', 'success');
            await loadRecentActions();
        } catch { showToast('Ошибка соединения', 'error'); }
    };

    window.closeResetStudentPasswordModal = () => {
        $('#resetStudentPasswordModal').classList.remove('visible');
        selectedStudentId = null;
        selectedStudentLogin = null;
    };

    window.confirmResetStudentPassword = async () => {
        if (!selectedStudentId) return;
        const loginCopy = selectedStudentLogin;
        const newPass = generateRandomPassword();
        try {
            const res = await apiFetch(`/api/admin/users/${selectedStudentId}/password`, {
                method: 'PUT',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ newPassword: newPass })
            });
            if (!res.ok) { showToast('Не удалось сбросить пароль', 'error'); return; }
            closeResetStudentPasswordModal();
            showGeneratedPasswordsModal([{ login: loginCopy, password: newPass }]);
            await loadRecentActions();
        } catch { showToast('Ошибка соединения', 'error'); }
    };

    // ========== РЕДАКТИРОВАНИЕ ПОЛЬЗОВАТЕЛЯ ==========
    window.openEditUserModal = (id, role, fullName, login, studyGroup) => {
        $('#editUserId').value = id;
        $('#editUserRole').value = role;
        $('#editFullName').value = fullName || '';
        $('#editLogin').value = login || '';
        $('#editUserError').classList.add('hidden');
        const lbl = $('#editLoginLabel');
        if (lbl) lbl.textContent = role === 'student' ? 'Номер студенческого билета' : 'Логин';

        if (role === 'student') {
            $('#editStudentGroupBlock').classList.remove('hidden');
            $('#editStudyGroup').value = studyGroup || '';
        } else {
            $('#editStudentGroupBlock').classList.add('hidden');
        }
        $('#editUserModal').classList.add('visible');
    };

    window.closeEditUserModal = () => $('#editUserModal').classList.remove('visible');

    window.submitEditUser = async () => {
        const id = $('#editUserId').value;
        const role = $('#editUserRole').value;
        const fullName = $('#editFullName').value.trim();
        const login = $('#editLogin').value.trim();
        const errorEl = $('#editUserError');
        errorEl.classList.add('hidden');

        const showErr = (m) => { errorEl.textContent = m; errorEl.classList.remove('hidden'); };

        if (!fullName) return showErr('Укажите ФИО.');
        if (!/^[a-zA-Z0-9]{3,20}$/.test(login)) return showErr('Логин: 3–20 символов (латиница и цифры).');

        const payload = { fullName, login, studyGroup: null };
        if (role === 'student') {
            const group = $('#editStudyGroup').value.trim().toUpperCase();
            if (!/^[А-ЯЁ]{3}-[0-9]{2}-[0-9]{2}$/.test(group)) return showErr('Группа должна быть в формате ИДБ-24-18.');
            payload.studyGroup = group;
        }

        try {
            const res = await apiFetch(`/api/admin/users/${id}`, {
                method: 'PUT',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify(payload)
            });
            if (!res.ok) {
                const err = await res.json().catch(() => ({}));
                return showErr(err.error || 'Ошибка при сохранении.');
            }
            closeEditUserModal();
            showToast('Данные обновлены', 'success');
            await Promise.all([loadStats(), loadRecentActions()]);
            if (role === 'student') {
                await loadStudyGroups();
                if (currentGroupName) openGroupEdit(currentGroupName);
            } else {
                await loadTeachers();
                renderTeachersTable();
            }
        } catch {
            showErr('Ошибка соединения с сервером.');
        }
    };

    // ========== ПОИСК И ВЫХОД ==========
    $('#group-search').addEventListener('input', renderGroupsTable);
    $('#teacher-search').addEventListener('input', renderTeachersTable);
    $('#adminLogoutLink')?.addEventListener('click', () => clearSession());

    // ========== СТАРТ ==========
    await Promise.all([loadStats(), loadStudyGroups(), loadTeachers(), loadRecentActions()]);
    switchTab('dashboard');
})();
