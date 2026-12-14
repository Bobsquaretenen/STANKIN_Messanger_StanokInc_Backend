-- =====================================================================
--  СТАНКИН Мессенджер — официальная 3-схемная структура PostgreSQL
--  Соответствует messenger_db_backup.sql (схемы: identity, chat, storage)
--  + таблица реакций (chat.message_reactions) и колонка chat.message.edited_at.
--  Скрипт идемпотентный: безопасно выполняется при каждом старте сервера.
-- =====================================================================

CREATE SCHEMA IF NOT EXISTS identity;
CREATE SCHEMA IF NOT EXISTS chat;
CREATE SCHEMA IF NOT EXISTS storage;

-- =====================================================================
--  1. СХЕМА identity (пользователи и аутентификация)
-- =====================================================================
CREATE TABLE IF NOT EXISTS identity.users (
    id_user       serial PRIMARY KEY,
    login         character varying(20) NOT NULL,
    password_hash text NOT NULL,
    full_name     character varying(60),
    study_group   character(9),
    role          text NOT NULL
);

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'users_login_key' AND conrelid = 'identity.users'::regclass) THEN
        ALTER TABLE identity.users ADD CONSTRAINT users_login_key UNIQUE (login);
    END IF;
END $$;

ALTER TABLE identity.users DROP CONSTRAINT IF EXISTS users_role_check;
ALTER TABLE identity.users ADD CONSTRAINT users_role_check
    CHECK (role = ANY (ARRAY['admin'::text, 'teacher'::text, 'student'::text]));

ALTER TABLE identity.users DROP CONSTRAINT IF EXISTS users_name_format;
ALTER TABLE identity.users ADD CONSTRAINT users_name_format
    CHECK (full_name IS NULL OR full_name::text ~ '^[А-Яа-яЁёA-Za-z][А-Яа-яЁёA-Za-z -]*$');

ALTER TABLE identity.users DROP CONSTRAINT IF EXISTS users_study_group_format;
ALTER TABLE identity.users ADD CONSTRAINT users_study_group_format
    CHECK (study_group IS NULL OR study_group ~ '^[А-ЯЁ]{3}-[0-9]{2}-[0-9]{2}$');

-- =====================================================================
--  2. СХЕМА storage (метаданные файлов и журнал действий story)
-- =====================================================================
CREATE TABLE IF NOT EXISTS storage.files (
    id_file          bigserial PRIMARY KEY,
    id_user_uploader integer,
    file_path        text NOT NULL,
    file_name        text NOT NULL,
    mime_type        character varying(100) NOT NULL,
    file_size        bigint NOT NULL,
    duration_sec     integer,
    created_at       timestamp without time zone DEFAULT now()
);

-- Исправляем несовместимость NOT NULL + ON DELETE SET NULL из сырого дампа
ALTER TABLE storage.files ALTER COLUMN id_user_uploader DROP NOT NULL;

-- Оригинальные имена файлов разных пользователей могут совпадать (уникален file_path!)
ALTER TABLE storage.files DROP CONSTRAINT IF EXISTS files_file_name_key;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'files_file_path_key' AND conrelid = 'storage.files'::regclass) THEN
        ALTER TABLE storage.files ADD CONSTRAINT files_file_path_key UNIQUE (file_path);
    END IF;
END $$;

ALTER TABLE storage.files DROP CONSTRAINT IF EXISTS files_id_user_uploader_fkey;
ALTER TABLE storage.files ADD CONSTRAINT files_id_user_uploader_fkey
    FOREIGN KEY (id_user_uploader) REFERENCES identity.users(id_user) ON DELETE SET NULL;

CREATE TABLE IF NOT EXISTS storage.story (
    id         serial PRIMARY KEY,
    action     text NOT NULL,
    subject    text,
    completed  boolean NOT NULL DEFAULT true,
    created_at timestamp with time zone NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS idx_story_created_at ON storage.story (created_at DESC);

-- =====================================================================
--  3. СХЕМА chat (чаты, участники, сообщения, вложения, прочтения, реакции)
-- =====================================================================
CREATE TABLE IF NOT EXISTS chat.group_chat (
    id_chat  serial PRIMARY KEY,
    title    character varying(100) NOT NULL,
    id_owner integer NOT NULL,
    rules    text,
    is_open  boolean DEFAULT true
);

ALTER TABLE chat.group_chat ALTER COLUMN title TYPE character varying(100);
ALTER TABLE chat.group_chat ALTER COLUMN is_open SET DEFAULT true;
UPDATE chat.group_chat SET is_open = true WHERE is_open IS NULL;

ALTER TABLE chat.group_chat DROP CONSTRAINT IF EXISTS group_chat_id_owner_fkey;
ALTER TABLE chat.group_chat ADD CONSTRAINT group_chat_id_owner_fkey
    FOREIGN KEY (id_owner) REFERENCES identity.users(id_user) ON DELETE CASCADE;

CREATE TABLE IF NOT EXISTS chat.chat_members (
    id_user integer NOT NULL,
    id_chat integer NOT NULL,
    CONSTRAINT chat_members_pkey PRIMARY KEY (id_user, id_chat)
);

ALTER TABLE chat.chat_members DROP CONSTRAINT IF EXISTS chat_members_id_chat_fkey;
ALTER TABLE chat.chat_members ADD CONSTRAINT chat_members_id_chat_fkey
    FOREIGN KEY (id_chat) REFERENCES chat.group_chat(id_chat) ON DELETE CASCADE;

ALTER TABLE chat.chat_members DROP CONSTRAINT IF EXISTS chat_members_id_user_fkey;
ALTER TABLE chat.chat_members ADD CONSTRAINT chat_members_id_user_fkey
    FOREIGN KEY (id_user) REFERENCES identity.users(id_user) ON DELETE CASCADE;

CREATE TABLE IF NOT EXISTS chat.message (
    id_message    serial PRIMARY KEY,
    id_chat       integer NOT NULL,
    id_user       integer NOT NULL,
    dispatch_time timestamp with time zone NOT NULL DEFAULT now(),
    info          text NOT NULL DEFAULT ''
);

ALTER TABLE chat.message ALTER COLUMN info SET DEFAULT '';
ALTER TABLE chat.message ADD COLUMN IF NOT EXISTS edited_at timestamp with time zone;

ALTER TABLE chat.message DROP CONSTRAINT IF EXISTS message_id_chat_fkey;
ALTER TABLE chat.message ADD CONSTRAINT message_id_chat_fkey
    FOREIGN KEY (id_chat) REFERENCES chat.group_chat(id_chat) ON DELETE CASCADE;

ALTER TABLE chat.message DROP CONSTRAINT IF EXISTS message_id_user_fkey;
ALTER TABLE chat.message ADD CONSTRAINT message_id_user_fkey
    FOREIGN KEY (id_user) REFERENCES identity.users(id_user) ON DELETE CASCADE;

CREATE INDEX IF NOT EXISTS idx_message_chat_time ON chat.message (id_chat, dispatch_time);

CREATE TABLE IF NOT EXISTS chat.message_attachments (
    id_message      integer NOT NULL,
    id_file         bigint NOT NULL,
    attachment_type character varying(20) NOT NULL DEFAULT 'file',
    CONSTRAINT message_attachments_pkey PRIMARY KEY (id_message, id_file)
);

-- Приводим id_file к bigint для полного совпадения с storage.files.id_file
ALTER TABLE chat.message_attachments ALTER COLUMN id_file TYPE bigint;

ALTER TABLE chat.message_attachments DROP CONSTRAINT IF EXISTS chk_attachment_type;
ALTER TABLE chat.message_attachments ADD CONSTRAINT chk_attachment_type
    CHECK (attachment_type::text = ANY (ARRAY['file','image','video','audio','voice','sticker','gif']::text[]));

ALTER TABLE chat.message_attachments DROP CONSTRAINT IF EXISTS message_attachments_id_message_fkey;
ALTER TABLE chat.message_attachments ADD CONSTRAINT message_attachments_id_message_fkey
    FOREIGN KEY (id_message) REFERENCES chat.message(id_message) ON DELETE CASCADE;

ALTER TABLE chat.message_attachments DROP CONSTRAINT IF EXISTS message_attachments_id_file_fkey;
ALTER TABLE chat.message_attachments ADD CONSTRAINT message_attachments_id_file_fkey
    FOREIGN KEY (id_file) REFERENCES storage.files(id_file) ON DELETE CASCADE;

CREATE INDEX IF NOT EXISTS idx_attachments_file ON chat.message_attachments USING btree (id_file);
CREATE INDEX IF NOT EXISTS idx_attachments_message ON chat.message_attachments USING btree (id_message);

CREATE TABLE IF NOT EXISTS chat.message_reads (
    id_message integer NOT NULL,
    id_user    integer NOT NULL,
    read_at    timestamp without time zone DEFAULT now(),
    CONSTRAINT message_reads_pkey PRIMARY KEY (id_message, id_user)
);

ALTER TABLE chat.message_reads DROP CONSTRAINT IF EXISTS message_reads_id_message_fkey;
ALTER TABLE chat.message_reads ADD CONSTRAINT message_reads_id_message_fkey
    FOREIGN KEY (id_message) REFERENCES chat.message(id_message) ON DELETE CASCADE;

ALTER TABLE chat.message_reads DROP CONSTRAINT IF EXISTS message_reads_id_user_fkey;
ALTER TABLE chat.message_reads ADD CONSTRAINT message_reads_id_user_fkey
    FOREIGN KEY (id_user) REFERENCES identity.users(id_user) ON DELETE CASCADE;

CREATE INDEX IF NOT EXISTS idx_message_reads_user ON chat.message_reads (id_user);

CREATE TABLE IF NOT EXISTS chat.message_reactions (
    id_message integer NOT NULL REFERENCES chat.message(id_message) ON DELETE CASCADE,
    id_user    integer NOT NULL REFERENCES identity.users(id_user)  ON DELETE CASCADE,
    emoji      character varying(16) NOT NULL,
    created_at timestamp with time zone NOT NULL DEFAULT now(),
    CONSTRAINT message_reactions_pkey PRIMARY KEY (id_message, id_user, emoji)
);

-- Выдаём права роли stankin, если она существует на сервере PostgreSQL
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'stankin') THEN
        GRANT USAGE ON SCHEMA identity, chat, storage TO stankin;
        GRANT ALL ON ALL TABLES IN SCHEMA identity, chat, storage TO stankin;
        GRANT ALL ON ALL SEQUENCES IN SCHEMA identity, chat, storage TO stankin;
    END IF;
END $$;
