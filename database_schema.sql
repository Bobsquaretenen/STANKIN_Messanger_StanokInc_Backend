-- =====================================================================
--  СТАНКИН Мессенджер — схема базы данных PostgreSQL
--  Скрипт идемпотентный: его можно выполнять многократно.
--  * На пустой БД создаёт все таблицы.
--  * На БД из старого дампа (messenger_db_backup.sql) добавляет
--    недостающие колонки/таблицы и обновляет ограничения.
--  Приложение выполняет этот скрипт автоматически при старте.
-- =====================================================================

-- ---------- Пользователи ----------
CREATE TABLE IF NOT EXISTS public.users (
    id_user       serial PRIMARY KEY,
    login         character varying(20) NOT NULL,
    password_hash text NOT NULL,
    full_name     character varying(60),
    study_group   character(9),
    role          text NOT NULL
);

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'users_login_key') THEN
        ALTER TABLE public.users ADD CONSTRAINT users_login_key UNIQUE (login);
    END IF;
END $$;

ALTER TABLE public.users DROP CONSTRAINT IF EXISTS users_role_check;
ALTER TABLE public.users ADD CONSTRAINT users_role_check
    CHECK (role = ANY (ARRAY['admin'::text, 'teacher'::text, 'student'::text]));

-- ФИО: кириллица/латиница, пробелы и дефисы
ALTER TABLE public.users DROP CONSTRAINT IF EXISTS users_name_format;
ALTER TABLE public.users ADD CONSTRAINT users_name_format
    CHECK (full_name IS NULL OR full_name::text ~ '^[А-Яа-яЁёA-Za-z][А-Яа-яЁёA-Za-z -]*$');

-- Учебная группа в формате «ИДБ-24-18»
ALTER TABLE public.users DROP CONSTRAINT IF EXISTS users_study_group_format;
ALTER TABLE public.users ADD CONSTRAINT users_study_group_format
    CHECK (study_group IS NULL OR study_group ~ '^[А-ЯЁ]{3}-[0-9]{2}-[0-9]{2}$');

-- ---------- Групповые чаты ----------
CREATE TABLE IF NOT EXISTS public.group_chat (
    id_chat  serial PRIMARY KEY,
    title    character varying(100) NOT NULL,
    id_owner integer NOT NULL,
    rules    text
);

ALTER TABLE public.group_chat ALTER COLUMN title TYPE character varying(100);
ALTER TABLE public.group_chat ADD COLUMN IF NOT EXISTS is_open    boolean NOT NULL DEFAULT true;
ALTER TABLE public.group_chat ADD COLUMN IF NOT EXISTS created_at timestamp with time zone NOT NULL DEFAULT now();

ALTER TABLE public.group_chat DROP CONSTRAINT IF EXISTS group_chat_id_owner_fkey;
ALTER TABLE public.group_chat ADD CONSTRAINT group_chat_id_owner_fkey
    FOREIGN KEY (id_owner) REFERENCES public.users(id_user) ON DELETE CASCADE;

-- ---------- Участники чатов ----------
CREATE TABLE IF NOT EXISTS public.chat_members (
    id_user integer NOT NULL,
    id_chat integer NOT NULL,
    CONSTRAINT chat_members_pkey PRIMARY KEY (id_user, id_chat)
);

ALTER TABLE public.chat_members DROP CONSTRAINT IF EXISTS chat_members_id_chat_fkey;
ALTER TABLE public.chat_members ADD CONSTRAINT chat_members_id_chat_fkey
    FOREIGN KEY (id_chat) REFERENCES public.group_chat(id_chat) ON DELETE CASCADE;
ALTER TABLE public.chat_members DROP CONSTRAINT IF EXISTS chat_members_id_user_fkey;
ALTER TABLE public.chat_members ADD CONSTRAINT chat_members_id_user_fkey
    FOREIGN KEY (id_user) REFERENCES public.users(id_user) ON DELETE CASCADE;

-- ---------- Сообщения ----------
CREATE TABLE IF NOT EXISTS public.message (
    id_message    serial PRIMARY KEY,
    id_chat       integer NOT NULL,
    id_user       integer NOT NULL,
    dispatch_time timestamp with time zone NOT NULL DEFAULT now(),
    info          text NOT NULL DEFAULT ''
);

-- Тип сообщения: text | image | video | file | voice | call
ALTER TABLE public.message ADD COLUMN IF NOT EXISTS msg_type  character varying(16) NOT NULL DEFAULT 'text';
ALTER TABLE public.message ADD COLUMN IF NOT EXISTS file_name text;
ALTER TABLE public.message ADD COLUMN IF NOT EXISTS file_path text;
ALTER TABLE public.message ADD COLUMN IF NOT EXISTS file_size bigint;
ALTER TABLE public.message ADD COLUMN IF NOT EXISTS mime_type text;
ALTER TABLE public.message ADD COLUMN IF NOT EXISTS edited_at timestamp with time zone;
ALTER TABLE public.message ALTER COLUMN info SET DEFAULT '';

ALTER TABLE public.message DROP CONSTRAINT IF EXISTS message_type_check;
ALTER TABLE public.message ADD CONSTRAINT message_type_check
    CHECK (msg_type IN ('text', 'image', 'video', 'file', 'voice', 'call'));

ALTER TABLE public.message DROP CONSTRAINT IF EXISTS message_id_chat_fkey;
ALTER TABLE public.message ADD CONSTRAINT message_id_chat_fkey
    FOREIGN KEY (id_chat) REFERENCES public.group_chat(id_chat) ON DELETE CASCADE;
ALTER TABLE public.message DROP CONSTRAINT IF EXISTS message_id_user_fkey;
ALTER TABLE public.message ADD CONSTRAINT message_id_user_fkey
    FOREIGN KEY (id_user) REFERENCES public.users(id_user) ON DELETE CASCADE;

CREATE INDEX IF NOT EXISTS ix_message_chat_time ON public.message (id_chat, dispatch_time);

-- ---------- Отметки о прочтении (решение проблемы «кто прочитал») ----------
CREATE TABLE IF NOT EXISTS public.message_reads (
    id_message integer NOT NULL REFERENCES public.message(id_message) ON DELETE CASCADE,
    id_user    integer NOT NULL REFERENCES public.users(id_user)      ON DELETE CASCADE,
    read_at    timestamp with time zone NOT NULL DEFAULT now(),
    CONSTRAINT message_reads_pkey PRIMARY KEY (id_message, id_user)
);
CREATE INDEX IF NOT EXISTS ix_message_reads_user ON public.message_reads (id_user);

-- ---------- Реакции на сообщения ----------
CREATE TABLE IF NOT EXISTS public.message_reactions (
    id_message integer NOT NULL REFERENCES public.message(id_message) ON DELETE CASCADE,
    id_user    integer NOT NULL REFERENCES public.users(id_user)      ON DELETE CASCADE,
    emoji      character varying(16) NOT NULL,
    created_at timestamp with time zone NOT NULL DEFAULT now(),
    CONSTRAINT message_reactions_pkey PRIMARY KEY (id_message, id_user, emoji)
);

-- ---------- Журнал последних действий администратора (персистентный) ----------
CREATE TABLE IF NOT EXISTS public.admin_activity (
    id_activity serial PRIMARY KEY,
    id_actor    integer REFERENCES public.users(id_user) ON DELETE SET NULL,
    action_type character varying(16) NOT NULL DEFAULT 'edit',
    title       character varying(120) NOT NULL,
    subtitle    character varying(255),
    created_at  timestamp with time zone NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_admin_activity_created ON public.admin_activity (created_at DESC);
