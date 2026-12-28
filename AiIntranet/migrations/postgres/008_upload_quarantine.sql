CREATE TABLE IF NOT EXISTS UploadQuarantineChunks (UploadId UUID NOT NULL, ChunkIndex INTEGER NOT NULL, Data BYTEA NOT NULL, PRIMARY KEY (UploadId, ChunkIndex));
