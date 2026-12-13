import { requireRole, apiFetch } from './auth.js';
import { VideoCallManager } from './videoCall.js';

function escapeHtml(s) {
    return String(s ?? '')
        .replace(/&/g, '&amp;').replace(/</g, '&lt;')
        .replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

function formatTimeSec(iso) {
    if (!iso) return '—';
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return '—';
    return d.toLocaleTimeString('ru-RU', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
}

document.addEventListener('DOMContentLoaded', async () => {
    const user = await requireRole(null);
    if (!user) return;

    const urlParams = new URLSearchParams(window.location.search);
    const chatId = parseInt(urlParams.get('chatId') || '0', 10);
    const mode = urlParams.get('mode') === 'audio' ? 'audio' : 'video';
    const chatTitle = urlParams.get('title');

    if (!chatId) {
        location.href = user.role === 'teacher' ? 'chatT.html' : 'chatS.html';
        return;
    }

    const titleEl = document.getElementById('chatTitleDisplay');
    if (titleEl) {
        titleEl.textContent = chatTitle ? decodeURIComponent(chatTitle) : `Чат #${chatId}`;
    }

    let seconds = 0;
    const timerEl = document.getElementById('callTimer');
    const timerInterval = setInterval(() => {
        seconds++;
        const m = String(Math.floor(seconds / 60)).padStart(2, '0');
        const s = String(seconds % 60).padStart(2, '0');
        if (timerEl) timerEl.textContent = `${m}:${s}`;
    }, 1000);

    const manager = new VideoCallManager({ chatId, mode, user });
    manager.updateModeBadge(mode);
    await manager.startCall();

    // ========== ПОСЕЩАЕМОСТЬ НА ЗВОНКЕ (СЕРВЕРНАЯ + WEBSOCKET) ==========
    const studentBtn = document.getElementById('studentAttendanceBtn');
    const teacherBtn = document.getElementById('teacherAttendanceBtn');
    const attendanceModal = document.getElementById('attendanceModal');
    const tableBody = document.getElementById('attendanceTableBody');
    const summaryEl = document.getElementById('attendanceSummary');

    function markStudentBtnChecked() {
        if (!studentBtn) return;
        studentBtn.disabled = true;
        studentBtn.title = 'Вы уже отметились';
        studentBtn.className = 'w-12 h-12 rounded-full bg-gray-800 flex items-center justify-center opacity-60 cursor-not-allowed border-none';
        studentBtn.innerHTML = '<i class="ph ph-check-circle text-xl text-green-500"></i>';
    }

    async function loadTeacherAttendanceTable() {
        if (!tableBody) return;
        tableBody.innerHTML = '<tr><td colspan="3" class="p-4 text-center text-gray-400">Загрузка данных...</td></tr>';
        try {
            const res = await apiFetch(`/api/chats/${chatId}/call/attendance`);
            if (!res.ok) throw new Error();
            const data = await res.json();
            const students = data.students || [];

            if (summaryEl) {
                summaryEl.textContent = `Отметились: ${data.presentCount || 0} из ${data.totalStudents || 0}`;
            }

            tableBody.innerHTML = '';
            if (!students.length) {
                tableBody.innerHTML = '<tr><td colspan="3" class="p-4 text-center text-gray-400">В чате нет студентов</td></tr>';
                return;
            }

            students.forEach(student => {
                const tr = document.createElement('tr');
                tr.className = 'border-b border-gray-800 last:border-0';
                const grp = student.studyGroup ? ` <span class="text-xs text-gray-400">(${escapeHtml(student.studyGroup)})</span>` : '';
                tr.innerHTML = `
                    <td class="p-4 font-medium text-white">${escapeHtml(student.fullName)}${grp}</td>
                    <td class="p-4 text-center">
                        ${student.present
                            ? '<span class="bg-green-500/20 text-green-400 px-3 py-1 rounded-full text-xs font-bold border border-green-500/30">Был(а)</span>'
                            : '<span class="bg-red-500/20 text-red-400 px-3 py-1 rounded-full text-xs font-bold border border-red-500/30">Не был(а)</span>'}
                    </td>
                    <td class="p-4 text-right text-gray-400 font-mono">
                        ${student.present ? formatTimeSec(student.checkedInAt) : '—'}
                    </td>
                `;
                tableBody.appendChild(tr);
            });
        } catch {
            tableBody.innerHTML = '<tr><td colspan="3" class="p-4 text-center text-red-400">Ошибка загрузки данных</td></tr>';
        }
    }

    if (user.role === 'student' && studentBtn) {
        studentBtn.classList.remove('hidden');
        studentBtn.classList.add('flex');

        // Проверяем, не отметился ли студент ранее в этом звонке
        try {
            const st = await apiFetch(`/api/chats/${chatId}/call/attendance`);
            if (st.ok) {
                const d = await st.json();
                if (d.checkedIn) markStudentBtnChecked();
            }
        } catch {}

        studentBtn.addEventListener('click', async () => {
            try {
                const res = await apiFetch(`/api/chats/${chatId}/call/attendance`, { method: 'POST' });
                if (res.ok) {
                    markStudentBtnChecked();
                } else {
                    const err = await res.json().catch(() => ({}));
                    alert(err.error || 'Не удалось отметиться');
                }
            } catch {}
        });
    } else if ((user.role === 'teacher' || user.role === 'admin') && teacherBtn) {
        teacherBtn.classList.remove('hidden');
        teacherBtn.classList.add('flex');

        teacherBtn.addEventListener('click', async () => {
            attendanceModal.classList.remove('hidden');
            attendanceModal.classList.add('flex');
            await loadTeacherAttendanceTable();
        });

        // Обновляем открытую таблицу посещаемости в реальном времени по WebSocket
        manager.ws.on('call:attendance-updated', (ev) => {
            if (ev.chatId === chatId && !attendanceModal.classList.contains('hidden')) {
                loadTeacherAttendanceTable();
            }
        });
    }

    window.closeAttendanceModal = () => {
        attendanceModal?.classList.add('hidden');
        attendanceModal?.classList.remove('flex');
    };

    attendanceModal?.addEventListener('click', (e) => {
        if (e.target === attendanceModal) window.closeAttendanceModal();
    });

    window.addEventListener('beforeunload', () => {
        clearInterval(timerInterval);
        manager.ws.send({ type: 'call:leave', chatId, endForAll: false });
    });
});
