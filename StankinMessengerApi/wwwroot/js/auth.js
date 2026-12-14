// ========== УПРАВЛЕНИЕ JWT-СЕССИЕЙ ==========

const TOKEN_KEY = 'authToken';
const USER_KEY = 'currentUser';

export function getToken() {
    const direct = localStorage.getItem(TOKEN_KEY);
    if (direct) return direct;
    const u = getUser();
    if (u && u.token) {
        localStorage.setItem(TOKEN_KEY, u.token);
        return u.token;
    }
    return '';
}

export function getUser() {
    try {
        return JSON.parse(localStorage.getItem(USER_KEY) || 'null');
    } catch {
        return null;
    }
}

export function setSession(data) {
    if (data.token) {
        localStorage.setItem(TOKEN_KEY, data.token);
    }
    const user = {
        idUser: data.idUser,
        login: data.login,
        fullName: data.fullName,
        studyGroup: data.studyGroup,
        role: data.role,
        token: data.token || getToken()
    };
    localStorage.setItem(USER_KEY, JSON.stringify(user));
    return user;
}

export function clearSession() {
    localStorage.removeItem(TOKEN_KEY);
    localStorage.removeItem(USER_KEY);
    localStorage.removeItem('activeChatId');
    localStorage.removeItem('sidebarHidden');
}

export function authHeaders(extra = {}) {
    const token = getToken();
    return token ? { ...extra, Authorization: `Bearer ${token}` } : { ...extra };
}

/** Добавляет ?access_token=... к URL (для <img>, <video>, <audio>, скачивания файлов и WebSocket). */
export function authUrl(url) {
    if (!url) return '';
    const token = getToken();
    if (!token) return url;
    const sep = url.includes('?') ? '&' : '?';
    return `${url}${sep}access_token=${encodeURIComponent(token)}`;
}

/** Обёртка fetch с автоматической подстановкой JWT и обработкой 401. */
export async function apiFetch(url, options = {}) {
    const headers = authHeaders(options.headers || {});
    const res = await fetch(url, { ...options, headers });

    if (res.status === 401) {
        clearSession();
        if (!location.pathname.endsWith('index.html') &&
            !location.pathname.endsWith('loginToAccountG.html') &&
            location.pathname !== '/') {
            location.href = 'index.html';
        }
        throw new Error('Unauthorized');
    }

    return res;
}

/** Проверяет актуальность JWT на сервере и соответствие роли. */
export async function requireRole(expectedRole) {
    const token = getToken();
    const cached = getUser();
    if (!token || !cached) {
        clearSession();
        location.href = 'index.html';
        return null;
    }

    try {
        const res = await apiFetch('/api/me');
        if (!res.ok) {
            clearSession();
            location.href = 'index.html';
            return null;
        }
        const user = await res.json();
        localStorage.setItem(USER_KEY, JSON.stringify({ ...user, token }));

        if (expectedRole && user.role !== expectedRole) {
            redirectByRole(user.role);
            return null;
        }
        return user;
    } catch {
        return null;
    }
}

export function redirectByRole(role) {
    if (role === 'admin') location.href = 'adminPan.html';
    else if (role === 'teacher') location.href = 'chatT.html';
    else location.href = 'chatS.html';
}
