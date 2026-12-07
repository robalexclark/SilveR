# Run from the repository root: Rscript build/tests/hasse-errors.R
local({
  workdir <- tempfile("hasse-errors-")
  dir.create(workdir)
  on.exit(unlink(workdir, recursive = TRUE))
  on.exit(graphics.off(), add = TRUE, after = FALSE)

  csv <- file.path(workdir, "analysis.csv")
  write.csv(data.frame(Treatment = c("A", "A", "B", "B"),
                       Treatments = c("X", "Y", "X", "Y")), csv, row.names = FALSE)

  helpers <- parse("SilveR/Scripts/Common_Functions.R")
  for (expr in helpers) {
    if (is.call(expr) && identical(expr[[1]], as.name("<-")) &&
        as.character(expr[[2]]) %in% c("namereplaceHD", "replace_ivs_bits")) eval(expr)
  }
  commandArgs <- function(...) c("", "", csv, "Treatment,Treatments", "NULL",
                                "Y", "red", "Y", "Y", "Y", "blue", "grey",
                                "2", "orange", "1.5", "1", "1", "1")
  branding <- "SilveR"
  jpegwidth <- jpegheight <- 7
  PlotResolution <- 72

  error <- tryCatch({
    source("SilveR/Scripts/HasseDiagramGenerator.R", local = TRUE)
    NULL
  }, error = identity)

  message <- paste("The program abbreviates factor names using the first 2 or 3 letters.",
                   "It has found that two factors have the same abbreviation.",
                   "Please rename to avoid this issue.")
  stopifnot(inherits(error, "error"), identical(conditionMessage(error), message))
  html <- paste(readLines(sub(".csv", ".html", csv), warn = FALSE), collapse = "\n")
  stopifnot(grepl(message, html, fixed = TRUE), !grepl("<img", html, fixed = TRUE))
  cat("Hasse abbreviation error is visible in HTML and preserved in the log.\n")
})
