CREATE TABLE IF NOT EXISTS UploadQuarantineChunks (UploadId TEXT NOT NULL, ChunkIndex INTEGER NOT NULL, Data BLOB NOT NULL, PRIMARY KEY (UploadId, ChunkIndex));
