import { setSession, redirectByRole } from './auth.js';

document.addEventListener('DOMContentLoaded', () => {
    const params = new URLSearchParams(window.location.search);
    const role = params.get('role') || 'student';

    const titleEl = document.getElementById('role-title');
    const loginLabel = document.getElementById('login-label');
    const loginInput = document.getElementById('login');

    if (role === 'teacher') {
        if (titleEl) titleEl.textContent = 'преподавателя';
        if (loginLabel) loginLabel.textContent = 'Логин преподавателя';
        if (loginInput) loginInput.placeholder = 'Введите текстовый логин';
        document.title = 'Вход в аккаунт преподавателя - СТАНКИН';
    } else if (role === 'admin') {
        if (titleEl) titleEl.textContent = 'администратора';
        if (loginLabel) loginLabel.textContent = 'Логин администратора';
        if (loginInput) loginInput.placeholder = 'Введите текстовый логин';
        document.title = 'Вход в аккаунт администратора - СТАНКИН';
    } else {
        if (titleEl) titleEl.textContent = 'студента';
        if (loginLabel) loginLabel.textContent = 'Номер студенческого билета';
        if (loginInput) loginInput.placeholder = 'Например: 241801';
        document.title = 'Вход в аккаунт студента - СТАНКИН';
    }

    const form = document.getElementById('loginForm');
    const errEl = document.getElementById('loginError');
    const submitBtn = document.getElementById('loginSubmitBtn');

    function showError(msg) {
        errEl.textContent = msg;
        errEl.classList.remove('hidden');
    }

    form.addEventListener('submit', async (e) => {
        e.preventDefault();

        const login = loginInput.value.trim();
        const password = document.getElementById('password').value.trim();

        errEl.classList.add('hidden');
        if (!login) {
            showError(role === 'student' ? 'Введите номер студенческого билета.' : 'Введите логин.');
            return;
        }
        if (!/^[a-zA-Z0-9]{3,20}$/.test(login)) {
            showError(role === 'student'
                ? 'Номер студенческого: 3–20 символов (цифры и латинские буквы).'
                : 'Логин: 3–20 символов, только латиница и цифры.');
            return;
        }
        if (!password) {
            showError('Введите пароль.');
            return;
        }

        submitBtn.disabled = true;
        submitBtn.textContent = 'Вход...';

        try {
            const res = await fetch('/api/login', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ login, password, role })
            });

            if (!res.ok) {
                let errText = 'Неверный логин, пароль или роль.';
                try {
                    const data = await res.json();
                    if (data && data.error) errText = data.error;
                } catch {}
                showError(errText);
                return;
            }

            const data = await res.json();
            const user = setSession(data);
            redirectByRole(user.role);
        } catch {
            showError('Ошибка соединения с сервером.');
        } finally {
            submitBtn.disabled = false;
            submitBtn.textContent = 'Войти в аккаунт';
        }
    });
});
