import { fileURLToPath } from 'node:url';
import { WebR } from 'webr';

const args = process.argv.slice(2);
const check = args[0] === '--check';
const job = process.env.SILVER_WEBR_JOB;
const id = process.env.SILVER_WEBR_ID;
const r = new WebR({
    RArgs: ['--vanilla', '--quiet', '--args', '--vanilla', '--args', `/job/${id}.csv`, ...args],
});
try {
    if (!check && (!job || !/^[0-9a-f-]+$/i.test(id))) {
        throw new Error('Invalid WebR worker arguments.');
    }
    await r.init();
    await r.FS.mkdir('/bundle-library');
    await r.FS.mount('NODEFS', { root: fileURLToPath(new URL('./library', import.meta.url)) }, '/bundle-library');
    await r.evalRVoid('.libPaths(c("/bundle-library", .Library))');
    if (check) {
        const packages = args.slice(1).map(name => JSON.stringify(name)).join(', ');
        const failures = await r.evalR(`Filter(nzchar, vapply(c(${packages}), function(p) {
            tryCatch({ loadNamespace(p); "" }, error = function(e) paste(p, conditionMessage(e)))
        }, character(1)))`);
        for (const failure of await failures.toArray()) console.error(failure);
        if ((await failures.toArray()).length) process.exitCode = 1;
        console.log(await r.evalRString('R.version.string'));
    } else {
        await r.FS.mkdir('/job');
        await r.FS.mount('NODEFS', { root: job }, '/job');
        const shelter = await new r.Shelter();
        const { result, output } = await shelter.captureR(`
            withCallingHandlers(
                tryCatch({
                    setwd("/job")
                    # Legacy analyses call quit() after writing a warning report.
                    quit <- function() {
                        stop(structure(list(message = "Analysis requested a normal exit"),
                            class = c("silver_analysis_quit", "condition")))
                    }
                    source("${id}.R", encoding = "UTF-8")
                    graphics.off()
                    TRUE
                }, silver_analysis_quit = function(e) {
                    graphics.off()
                    TRUE
                }, error = function(e) {
                    cat("Error: ", conditionMessage(e), "\\n", sep = "", file = stderr())
                    FALSE
                }),
                warning = function(w) {
                    cat("Warning: ", conditionMessage(w), "\\n", sep = "", file = stderr())
                    invokeRestart("muffleWarning")
                },
                message = function(m) {
                    cat(conditionMessage(m), file = stderr())
                    invokeRestart("muffleMessage")
                }
            )
        `, { captureGraphics: false, captureConditions: false });
        for (const { type, data } of output) {
            if (type === 'stdout') console.log(data);
            else console.error(data);
        }
        if (!(await result.toArray())[0]) process.exitCode = 1;
    }
} catch (error) {
    console.error(error.message);
    process.exitCode = 1;
} finally {
    r.close();
}
