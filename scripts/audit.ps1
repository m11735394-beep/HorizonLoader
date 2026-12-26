}
finally {
  $bepInExArchive.Dispose()
}

if ($windowCode -notmatch 'ContentRendered' -or
    $windowCode -notmatch '_startupInitializationStarted' -or
    $windowCode -notmatch 'InitializeBeforeDisplayAsync' -or
    $windowCode -match 'Loaded\s*\+=\s*async') {
  throw "Main window must share deferred startup initialization with the splash screen."
}

if ($appCode -notmatch 'window\.Show\(\)' -or
    $appCode -notmatch 'Dispatcher\.BeginInvoke' -or
    $appCode -notmatch 'StartMainWindowSafely' -or
    $appCode -notmatch 'StartupRecoveryService\.PrepareSafeStartup' -or
    $appCode -match 'Task\.WhenAll\(initialization' -or
    $appCode -match 'TimeSpan\.FromMilliseconds\(1200\)' -or
    $windowCode -notmatch 'ContentRendered \+=' -or
    $windowCode -notmatch 'AnimateWindowContentEntry\(\)' -or
    $windowCode -notmatch 'TimeSpan\.FromMilliseconds\(160\)') {
  throw "The main window startup must be dispatcher-deferred, crash-safe, and retain the existing 160 ms reveal animation."
}