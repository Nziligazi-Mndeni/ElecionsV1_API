IF OBJECT_ID(N'dbo.elections', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.elections (
        id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_elections PRIMARY KEY,
        name NVARCHAR(200) NOT NULL,
        start_at DATETIMEOFFSET NOT NULL,
        end_at DATETIMEOFFSET NOT NULL,
        status NVARCHAR(20) NOT NULL CONSTRAINT df_elections_status DEFAULT N'scheduled',
        created_at DATETIMEOFFSET NOT NULL CONSTRAINT df_elections_created DEFAULT SYSDATETIMEOFFSET(),
        updated_at DATETIMEOFFSET NOT NULL CONSTRAINT df_elections_updated DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT ck_elections_window CHECK (end_at > start_at),
        CONSTRAINT ck_elections_status CHECK (status IN (N'scheduled', N'open', N'closed'))
    );
END;

IF OBJECT_ID(N'dbo.voters', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.voters (
        id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_voters PRIMARY KEY,
        id_number VARCHAR(13) NOT NULL,
        is_registered BIT NOT NULL CONSTRAINT df_voters_registered DEFAULT 0,
        region NVARCHAR(200) NOT NULL,
        last_voted_election_id BIGINT NULL,
        created_at DATETIMEOFFSET NOT NULL CONSTRAINT df_voters_created DEFAULT SYSDATETIMEOFFSET(),
        updated_at DATETIMEOFFSET NOT NULL CONSTRAINT df_voters_updated DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT uq_voters_id_number UNIQUE (id_number),
        CONSTRAINT fk_voters_last_election FOREIGN KEY (last_voted_election_id) REFERENCES dbo.elections(id)
    );
END;

IF OBJECT_ID(N'dbo.staff', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.staff (
        id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_staff PRIMARY KEY,
        email NVARCHAR(320) NOT NULL,
        password_hash NVARCHAR(200) NOT NULL,
        role NVARCHAR(30) NOT NULL,
        region NVARCHAR(200) NULL,
        status NVARCHAR(20) NOT NULL CONSTRAINT df_staff_status DEFAULT N'pending',
        created_at DATETIMEOFFSET NOT NULL CONSTRAINT df_staff_created DEFAULT SYSDATETIMEOFFSET(),
        updated_at DATETIMEOFFSET NOT NULL CONSTRAINT df_staff_updated DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT uq_staff_email UNIQUE (email),
        CONSTRAINT ck_staff_role CHECK (role IN (N'regional_counter', N'systems_admin')),
        CONSTRAINT ck_staff_status CHECK (status IN (N'pending', N'active', N'disabled')),
        CONSTRAINT ck_staff_region_role CHECK (
            (role = N'systems_admin' AND region IS NULL) OR
            (role = N'regional_counter' AND region IS NOT NULL)
        )
    );
END;

IF OBJECT_ID(N'dbo.votes', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.votes (
        id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_votes PRIMARY KEY,
        election_id BIGINT NOT NULL,
        voter_id BIGINT NOT NULL,
        candidate_id NVARCHAR(200) NOT NULL,
        region NVARCHAR(200) NOT NULL,
        created_at DATETIMEOFFSET NOT NULL CONSTRAINT df_votes_created DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT uq_votes_election_voter UNIQUE (election_id, voter_id),
        CONSTRAINT fk_votes_election FOREIGN KEY (election_id) REFERENCES dbo.elections(id),
        CONSTRAINT fk_votes_voter FOREIGN KEY (voter_id) REFERENCES dbo.voters(id)
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.votes') AND name = N'ix_votes_election_region')
    CREATE INDEX ix_votes_election_region ON dbo.votes(election_id, region);

IF OBJECT_ID(N'dbo.audit_log', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.audit_log (
        id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_audit_log PRIMARY KEY,
        actor_type NVARCHAR(30) NOT NULL,
        actor_id BIGINT NULL,
        action NVARCHAR(100) NOT NULL,
        metadata NVARCHAR(MAX) NOT NULL CONSTRAINT df_audit_metadata DEFAULT N'{}',
        created_at DATETIMEOFFSET NOT NULL CONSTRAINT df_audit_created DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT ck_audit_metadata_json CHECK (ISJSON(metadata) = 1)
    );
END;
