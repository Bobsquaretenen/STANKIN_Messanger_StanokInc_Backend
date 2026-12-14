--
-- PostgreSQL database dump
--

--\restrict DScf4vCZAbXzb7E8N9lSz7Dfde4ChOdbBYHTJvIxUUG7DChLbWfGuPr5xZwIqSt

-- Dumped from database version 18.6 (Debian 18.6-1.pgdg13+2)
-- Dumped by pg_dump version 18.6 (Debian 18.6-1.pgdg13+2)

SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET transaction_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

--
-- Name: chat; Type: SCHEMA; Schema: -; Owner: postgres
--

CREATE SCHEMA chat;


ALTER SCHEMA chat OWNER TO postgres;

--
-- Name: identity; Type: SCHEMA; Schema: -; Owner: postgres
--

CREATE SCHEMA identity;


ALTER SCHEMA identity OWNER TO postgres;

--
-- Name: public; Type: SCHEMA; Schema: -; Owner: stankin
--

-- *not* creating schema, since initdb creates it


ALTER SCHEMA public OWNER TO stankin;

--
-- Name: storage; Type: SCHEMA; Schema: -; Owner: postgres
--

CREATE SCHEMA storage;


ALTER SCHEMA storage OWNER TO postgres;

SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: chat_members; Type: TABLE; Schema: chat; Owner: postgres
--

CREATE TABLE chat.chat_members (
    id_user integer NOT NULL,
    id_chat integer NOT NULL
);


ALTER TABLE chat.chat_members OWNER TO postgres;

--
-- Name: group_chat; Type: TABLE; Schema: chat; Owner: postgres
--

CREATE TABLE chat.group_chat (
    id_chat integer NOT NULL,
    title character varying(30) NOT NULL,
    id_owner integer NOT NULL,
    rules text,
    is_open boolean
);


ALTER TABLE chat.group_chat OWNER TO postgres;

--
-- Name: group_chat_id_chat_seq; Type: SEQUENCE; Schema: chat; Owner: postgres
--

CREATE SEQUENCE chat.group_chat_id_chat_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


ALTER SEQUENCE chat.group_chat_id_chat_seq OWNER TO postgres;

--
-- Name: group_chat_id_chat_seq; Type: SEQUENCE OWNED BY; Schema: chat; Owner: postgres
--

ALTER SEQUENCE chat.group_chat_id_chat_seq OWNED BY chat.group_chat.id_chat;


--
-- Name: message; Type: TABLE; Schema: chat; Owner: postgres
--

CREATE TABLE chat.message (
    id_message integer NOT NULL,
    id_chat integer NOT NULL,
    id_user integer NOT NULL,
    dispatch_time timestamp with time zone DEFAULT now() NOT NULL,
    info text NOT NULL
);


ALTER TABLE chat.message OWNER TO postgres;

--
-- Name: message_attachments; Type: TABLE; Schema: chat; Owner: postgres
--

CREATE TABLE chat.message_attachments (
    id_message integer NOT NULL,
    id_file integer NOT NULL,
    attachment_type character varying(20) DEFAULT 'file'::character varying NOT NULL,
    CONSTRAINT chk_attachment_type CHECK (((attachment_type)::text = ANY ((ARRAY['file'::character varying, 'image'::character varying, 'video'::character varying, 'audio'::character varying, 'voice'::character varying, 'sticker'::character varying, 'gif'::character varying])::text[])))
);


ALTER TABLE chat.message_attachments OWNER TO postgres;

--
-- Name: message_id_message_seq; Type: SEQUENCE; Schema: chat; Owner: postgres
--

CREATE SEQUENCE chat.message_id_message_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


ALTER SEQUENCE chat.message_id_message_seq OWNER TO postgres;

--
-- Name: message_id_message_seq; Type: SEQUENCE OWNED BY; Schema: chat; Owner: postgres
--

ALTER SEQUENCE chat.message_id_message_seq OWNED BY chat.message.id_message;


--
-- Name: message_reads; Type: TABLE; Schema: chat; Owner: postgres
--

CREATE TABLE chat.message_reads (
    id_message integer NOT NULL,
    id_user integer NOT NULL,
    read_at timestamp without time zone DEFAULT now()
);


ALTER TABLE chat.message_reads OWNER TO postgres;

--
-- Name: users; Type: TABLE; Schema: identity; Owner: postgres
--

CREATE TABLE identity.users (
    id_user integer NOT NULL,
    login character varying(20) NOT NULL,
    password_hash text NOT NULL,
    full_name character varying(60),
    study_group character(9),
    role text NOT NULL,
    CONSTRAINT users_name_format CHECK (((full_name IS NULL) OR ((full_name)::text ~ '^[А-Яа-яЁё][А-Яа-яЁё -]*$'::text))),
    CONSTRAINT users_role_check CHECK ((role = ANY (ARRAY['admin'::text, 'teacher'::text, 'student'::text]))),
    CONSTRAINT users_study_group_format CHECK (((study_group IS NULL) OR (study_group ~ '^[А-Я]{3}-[0-9]{2}-[0-9]{2}$'::text)))
);


ALTER TABLE identity.users OWNER TO postgres;

--
-- Name: users_id_user_seq; Type: SEQUENCE; Schema: identity; Owner: postgres
--

CREATE SEQUENCE identity.users_id_user_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


ALTER SEQUENCE identity.users_id_user_seq OWNER TO postgres;

--
-- Name: users_id_user_seq; Type: SEQUENCE OWNED BY; Schema: identity; Owner: postgres
--

ALTER SEQUENCE identity.users_id_user_seq OWNED BY identity.users.id_user;


--
-- Name: files; Type: TABLE; Schema: storage; Owner: postgres
--

CREATE TABLE storage.files (
    id_file bigint NOT NULL,
    id_user_uploader integer NOT NULL,
    file_path text NOT NULL,
    file_name text NOT NULL,
    mime_type character varying(100) NOT NULL,
    file_size bigint NOT NULL,
    duration_sec integer,
    created_at timestamp without time zone DEFAULT now()
);


ALTER TABLE storage.files OWNER TO postgres;

--
-- Name: files_id_file_seq; Type: SEQUENCE; Schema: storage; Owner: postgres
--

CREATE SEQUENCE storage.files_id_file_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


ALTER SEQUENCE storage.files_id_file_seq OWNER TO postgres;

--
-- Name: files_id_file_seq; Type: SEQUENCE OWNED BY; Schema: storage; Owner: postgres
--

ALTER SEQUENCE storage.files_id_file_seq OWNED BY storage.files.id_file;


--
-- Name: story; Type: TABLE; Schema: storage; Owner: postgres
--

CREATE TABLE storage.story (
    id integer NOT NULL,
    action text NOT NULL,
    subject text,
    completed boolean NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


ALTER TABLE storage.story OWNER TO postgres;

--
-- Name: story_id_seq; Type: SEQUENCE; Schema: storage; Owner: postgres
--

CREATE SEQUENCE storage.story_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


ALTER SEQUENCE storage.story_id_seq OWNER TO postgres;

--
-- Name: story_id_seq; Type: SEQUENCE OWNED BY; Schema: storage; Owner: postgres
--

ALTER SEQUENCE storage.story_id_seq OWNED BY storage.story.id;


--
-- Name: group_chat id_chat; Type: DEFAULT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.group_chat ALTER COLUMN id_chat SET DEFAULT nextval('chat.group_chat_id_chat_seq'::regclass);


--
-- Name: message id_message; Type: DEFAULT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.message ALTER COLUMN id_message SET DEFAULT nextval('chat.message_id_message_seq'::regclass);


--
-- Name: users id_user; Type: DEFAULT; Schema: identity; Owner: postgres
--

ALTER TABLE ONLY identity.users ALTER COLUMN id_user SET DEFAULT nextval('identity.users_id_user_seq'::regclass);


--
-- Name: files id_file; Type: DEFAULT; Schema: storage; Owner: postgres
--

ALTER TABLE ONLY storage.files ALTER COLUMN id_file SET DEFAULT nextval('storage.files_id_file_seq'::regclass);


--
-- Name: story id; Type: DEFAULT; Schema: storage; Owner: postgres
--

ALTER TABLE ONLY storage.story ALTER COLUMN id SET DEFAULT nextval('storage.story_id_seq'::regclass);


--
-- Name: chat_members chat_members_pkey; Type: CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.chat_members
    ADD CONSTRAINT chat_members_pkey PRIMARY KEY (id_user, id_chat);


--
-- Name: group_chat group_chat_pkey; Type: CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.group_chat
    ADD CONSTRAINT group_chat_pkey PRIMARY KEY (id_chat);


--
-- Name: message_attachments message_attachments_pkey; Type: CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.message_attachments
    ADD CONSTRAINT message_attachments_pkey PRIMARY KEY (id_message, id_file);


--
-- Name: message message_pkey; Type: CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.message
    ADD CONSTRAINT message_pkey PRIMARY KEY (id_message);


--
-- Name: message_reads message_reads_pkey; Type: CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.message_reads
    ADD CONSTRAINT message_reads_pkey PRIMARY KEY (id_message, id_user);


--
-- Name: users users_login_key; Type: CONSTRAINT; Schema: identity; Owner: postgres
--

ALTER TABLE ONLY identity.users
    ADD CONSTRAINT users_login_key UNIQUE (login);


--
-- Name: users users_pkey; Type: CONSTRAINT; Schema: identity; Owner: postgres
--

ALTER TABLE ONLY identity.users
    ADD CONSTRAINT users_pkey PRIMARY KEY (id_user);


--
-- Name: files files_file_name_key; Type: CONSTRAINT; Schema: storage; Owner: postgres
--

ALTER TABLE ONLY storage.files
    ADD CONSTRAINT files_file_name_key UNIQUE (file_name);


--
-- Name: files files_file_path_key; Type: CONSTRAINT; Schema: storage; Owner: postgres
--

ALTER TABLE ONLY storage.files
    ADD CONSTRAINT files_file_path_key UNIQUE (file_path);


--
-- Name: files files_pkey; Type: CONSTRAINT; Schema: storage; Owner: postgres
--

ALTER TABLE ONLY storage.files
    ADD CONSTRAINT files_pkey PRIMARY KEY (id_file);


--
-- Name: story story_pkey; Type: CONSTRAINT; Schema: storage; Owner: postgres
--

ALTER TABLE ONLY storage.story
    ADD CONSTRAINT story_pkey PRIMARY KEY (id);


--
-- Name: idx_attachments_file; Type: INDEX; Schema: chat; Owner: postgres
--

CREATE INDEX idx_attachments_file ON chat.message_attachments USING btree (id_file);


--
-- Name: idx_attachments_message; Type: INDEX; Schema: chat; Owner: postgres
--

CREATE INDEX idx_attachments_message ON chat.message_attachments USING btree (id_message);


--
-- Name: chat_members chat_members_id_chat_fkey; Type: FK CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.chat_members
    ADD CONSTRAINT chat_members_id_chat_fkey FOREIGN KEY (id_chat) REFERENCES chat.group_chat(id_chat);


--
-- Name: chat_members chat_members_id_user_fkey; Type: FK CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.chat_members
    ADD CONSTRAINT chat_members_id_user_fkey FOREIGN KEY (id_user) REFERENCES identity.users(id_user);


--
-- Name: group_chat group_chat_id_owner_fkey; Type: FK CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.group_chat
    ADD CONSTRAINT group_chat_id_owner_fkey FOREIGN KEY (id_owner) REFERENCES identity.users(id_user);


--
-- Name: message_attachments message_attachments_id_file_fkey; Type: FK CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.message_attachments
    ADD CONSTRAINT message_attachments_id_file_fkey FOREIGN KEY (id_file) REFERENCES storage.files(id_file) ON DELETE CASCADE;


--
-- Name: message_attachments message_attachments_id_message_fkey; Type: FK CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.message_attachments
    ADD CONSTRAINT message_attachments_id_message_fkey FOREIGN KEY (id_message) REFERENCES chat.message(id_message) ON DELETE CASCADE;


--
-- Name: message message_id_chat_fkey; Type: FK CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.message
    ADD CONSTRAINT message_id_chat_fkey FOREIGN KEY (id_chat) REFERENCES chat.group_chat(id_chat);


--
-- Name: message message_id_user_fkey; Type: FK CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.message
    ADD CONSTRAINT message_id_user_fkey FOREIGN KEY (id_user) REFERENCES identity.users(id_user);


--
-- Name: message_reads message_reads_id_message_fkey; Type: FK CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.message_reads
    ADD CONSTRAINT message_reads_id_message_fkey FOREIGN KEY (id_message) REFERENCES chat.message(id_message) ON DELETE CASCADE;


--
-- Name: message_reads message_reads_id_user_fkey; Type: FK CONSTRAINT; Schema: chat; Owner: postgres
--

ALTER TABLE ONLY chat.message_reads
    ADD CONSTRAINT message_reads_id_user_fkey FOREIGN KEY (id_user) REFERENCES identity.users(id_user) ON DELETE CASCADE;


--
-- Name: files files_id_user_uploader_fkey; Type: FK CONSTRAINT; Schema: storage; Owner: postgres
--

ALTER TABLE ONLY storage.files
    ADD CONSTRAINT files_id_user_uploader_fkey FOREIGN KEY (id_user_uploader) REFERENCES identity.users(id_user) ON DELETE SET NULL;


--
-- Name: TABLE chat_members; Type: ACL; Schema: chat; Owner: postgres
--

GRANT ALL ON TABLE chat.chat_members TO stankin;


--
-- Name: TABLE group_chat; Type: ACL; Schema: chat; Owner: postgres
--

GRANT ALL ON TABLE chat.group_chat TO stankin;


--
-- Name: SEQUENCE group_chat_id_chat_seq; Type: ACL; Schema: chat; Owner: postgres
--

GRANT ALL ON SEQUENCE chat.group_chat_id_chat_seq TO stankin;


--
-- Name: TABLE message; Type: ACL; Schema: chat; Owner: postgres
--

GRANT ALL ON TABLE chat.message TO stankin;


--
-- Name: SEQUENCE message_id_message_seq; Type: ACL; Schema: chat; Owner: postgres
--

GRANT ALL ON SEQUENCE chat.message_id_message_seq TO stankin;


--
-- Name: TABLE users; Type: ACL; Schema: identity; Owner: postgres
--

GRANT ALL ON TABLE identity.users TO stankin;


--
-- Name: SEQUENCE users_id_user_seq; Type: ACL; Schema: identity; Owner: postgres
--

GRANT ALL ON SEQUENCE identity.users_id_user_seq TO stankin;


--
-- Name: DEFAULT PRIVILEGES FOR SEQUENCES; Type: DEFAULT ACL; Schema: public; Owner: postgres
--

ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT ALL ON SEQUENCES TO stankin;


--
-- Name: DEFAULT PRIVILEGES FOR FUNCTIONS; Type: DEFAULT ACL; Schema: public; Owner: postgres
--

ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT ALL ON FUNCTIONS TO stankin;


--
-- Name: DEFAULT PRIVILEGES FOR TABLES; Type: DEFAULT ACL; Schema: public; Owner: postgres
--

ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT ALL ON TABLES TO stankin;


--
-- PostgreSQL database dump complete
--
-- =====================================================================
-- CUSTOM: полный доступ stankin ко всей БД + админ admin/admin
-- =====================================================================

-- 1) Расширяем права stankin на ВСЕ объекты БД
--    (в исходном дампе stankin не имел доступа к message_attachments,
--     message_reads, files, story и их последовательностям)
GRANT USAGE ON SCHEMA chat, identity, storage TO stankin;

GRANT ALL PRIVILEGES ON ALL TABLES    IN SCHEMA chat, identity, storage TO stankin;
GRANT ALL PRIVILEGES ON ALL SEQUENCES IN SCHEMA chat, identity, storage TO stankin;
GRANT ALL PRIVILEGES ON ALL FUNCTIONS IN SCHEMA chat, identity, storage TO stankin;

-- Права на объекты, которые будут созданы в этих схемах в будущем
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA chat
    GRANT ALL ON TABLES    TO stankin;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA chat
    GRANT ALL ON SEQUENCES TO stankin;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA identity
    GRANT ALL ON TABLES    TO stankin;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA identity
    GRANT ALL ON SEQUENCES TO stankin;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA storage
    GRANT ALL ON TABLES    TO stankin;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA storage
    GRANT ALL ON SEQUENCES TO stankin;

-- 2) Создаём админа: login = admin, password = admin
--    Хэш пароля генерируется через pgcrypto (bcrypt, cost=12).
CREATE EXTENSION IF NOT EXISTS pgcrypto;

INSERT INTO identity.users (login, password_hash, full_name, study_group, role)
VALUES (
    'admin',
    crypt('admin', gen_salt('bf', 12)),   -- bcrypt-хэш пароля 'admin'
    'Администратор',                      -- проходит CHECK users_name_format
    NULL,                                 -- study_group допускает NULL
    'admin'                               -- проходит CHECK users_role_check
)
ON CONFLICT (login) DO UPDATE
    SET password_hash = EXCLUDED.password_hash,
        role          = EXCLUDED.role;


--\unrestrict DScf4vCZAbXzb7E8N9lSz7Dfde4ChOdbBYHTJvIxUUG7DChLbWfGuPr5xZwIqSt

