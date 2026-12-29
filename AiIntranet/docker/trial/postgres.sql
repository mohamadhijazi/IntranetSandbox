-- Run once by initdb. The application owns only its own database.
DO $$
BEGIN
    EXECUTE format('CREATE ROLE intranet LOGIN PASSWORD %L',
        btrim(pg_read_file('/run/database/app-password'), E'\r\n'));
END $$;
ALTER DATABASE intranet OWNER TO intranet;
