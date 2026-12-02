using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class JobDueTriggerOnInsertAndUpdate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
          migrationBuilder.Sql("""
            create function fn_jobs_notify_trigger() returns trigger as $fn_jobs_notify_trigger$
              begin
                perform pg_notify('jobs_due', '');
                return null;
              end;
            $fn_jobs_notify_trigger$ LANGUAGE plpgsql;

            create trigger tr_job_insert_or_update_notify
            after insert or update of due_at on jobs
            for each row when (new.due_at is not null)
            execute function fn_jobs_notify_trigger();
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
          migrationBuilder.Sql("""
            drop trigger tr_job_insert_or_update_notify on jobs;
            drop function fn_jobs_notify_trigger();
            """);
        }
    }
}
