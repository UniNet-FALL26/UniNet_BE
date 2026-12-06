"""Verification only. Remote writes confined to a new run under the approved synthetic root.
No Azure requests, credentials, resources, old journal edits, resets or remounts.
"""
import errno
import fcntl
import hashlib
import json
import os
import select
import stat
import subprocess
import sys
import uuid
from pathlib import Path

ROOT = Path.home() / 'clouddrive/uninet-persistence-test'
SOURCE = '//stuninetcs395259d2.file.core.windows.net/uninet-cloudshell'


def need(ok, category):
    if not ok:
        raise RuntimeError(category)


def command(args):
    p = subprocess.run(args, capture_output=True, text=True, timeout=15)
    need(p.returncode == 0, 'READ_COMMAND_FAILED')
    return p.stdout


def write_new(path, data):
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, 'O_NOFOLLOW', 0), 0o600)
    with os.fdopen(fd, 'wb') as f:
        f.write(data); f.flush(); os.fsync(f.fileno())


def valid(path, operation):
    try:
        d = json.loads(path.read_bytes())
    except (json.JSONDecodeError, UnicodeDecodeError):
        return False
    return (set(d) == {'schema', 'operation', 'state'} and d['schema'] == 1
            and d['operation'] == operation and d['state'] in ('PREPARED', 'RECOVERED'))


def visible_lock_rows(output):
    # util-linux may emit no bytes with no visible rows. This is NOT a global no-lock proof.
    if not output.strip():
        return []
    d = json.loads(output)
    need(isinstance(d, dict) and ('locks' in d) and (d['locks'] is None or isinstance(d['locks'], list)), 'LOCK_LIST_SHAPE_UNVERIFIED')
    return d['locks'] or []


def main():
    stage = 'READ_ONLY_STORAGE_IDENTITY'
    run = None
    result = {'schema': 1, 'test': 'synthetic-only', 'crossSessionLocking': 'NOT_TESTED', 'azureResourceWrites': 0}
    children = []
    try:
        need(Path.home() == Path('/home/trangtanduoc'), 'HOME_IDENTITY_MISMATCH')
        need(ROOT.is_dir() and not ROOT.is_symlink(), 'EXISTING_TEST_ROOT_REQUIRED')
        mount = json.loads(command(['findmnt', '-J', '-T', str(ROOT), '-o', 'SOURCE,TARGET,FSTYPE,OPTIONS']))['filesystems'][0]
        need(mount['source'] == SOURCE and mount['fstype'] == 'cifs', 'STORAGE_IDENTITY_MISMATCH')
        need(ROOT.resolve().parent == Path('/usr/csuser/clouddrive'), 'TEST_ROOT_ESCAPE')
        safe_options = [x for x in mount['options'].split(',') if x in ('noperm', 'nobrl', 'nosharesock', 'cache=strict') or x.startswith(('vers=', 'file_mode=', 'dir_mode='))]
        usage = os.statvfs(ROOT)
        need(usage.f_bavail * usage.f_frsize > 16 * 1024 * 1024, 'INSUFFICIENT_SPACE')
        locks = visible_lock_rows(command(['lslocks', '-J', '-o', 'PATH,PID,MODE']))
        held = [x for x in locks if 'uninet-persistence-test' in str(x.get('path', ''))]
        result.update(mountSource=mount['source'], mountTarget=mount['target'], safeMountOptions=safe_options,
                      freeBytes=usage.f_bavail * usage.f_frsize, visibleExistingLocalLocks=held)
        need(not held, 'EXISTING_VISIBLE_SYNTHETIC_LOCK_HELD')
        stage = 'CREATE_OWN_SYNTHETIC_NAMESPACE'
        run = ROOT / ('final-verification-' + str(uuid.uuid4()))
        run.mkdir(mode=0o700)
        operation = str(uuid.uuid4())
        write_new(run / 'ownership.json', json.dumps({'test': 'agent-synthetic-verification', 'operation': operation}).encode())
        result.update(runDirectory=str(run), operation=operation)

        stage = 'PROCESS_TERMINATION_SIMULATION'
        prepared = {'schema': 1, 'operation': operation, 'state': 'PREPARED'}
        child = 'import os,json,sys; p=sys.argv[1]; fd=os.open(p,os.O_CREAT|os.O_EXCL|os.O_WRONLY,0o600); os.write(fd,sys.argv[2].encode()); os.fsync(fd); os.close(fd); os._exit(91)'
        p = subprocess.run([sys.executable, '-c', child, str(run / 'journal.json'), json.dumps(prepared)], capture_output=True, timeout=15)
        need(p.returncode == 91 and valid(run / 'journal.json', operation), 'PREPARED_PROCESS_EXIT_FAILED')
        result['preparedChildExit'] = p.returncode
        recovery = '''import os,json,sys,fcntl
from pathlib import Path
r=Path(sys.argv[1]); op=sys.argv[2]
with open(r/'recovery.lock','a+b') as lock:
 fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
 d=json.loads((r/'journal.json').read_bytes())
 assert d=={'schema':1,'operation':op,'state':d['state']} and d['state'] in ('PREPARED','RECOVERED')
 if d['state']=='PREPARED':
  fd=os.open(r/'synthetic-effect.once',os.O_WRONLY|os.O_CREAT|os.O_EXCL,0o600);os.write(fd,op.encode());os.fsync(fd);os.close(fd)
  d['state']='RECOVERED'
  with open(r/'journal.owned.tmp','xb') as f: f.write(json.dumps(d).encode());f.flush();os.fsync(f.fileno())
  os.replace(r/'journal.owned.tmp',r/'journal.json')
 print(json.dumps({'state':d['state'],'effectCount':len(list(r.glob('synthetic-effect.once')))}))
'''
        for attempt in range(2):
            p = subprocess.run([sys.executable, '-c', recovery, str(run), operation], capture_output=True, text=True, timeout=15)
            need(p.returncode == 0, 'RECOVERY_PROCESS_FAILED')
            report = json.loads(p.stdout)
            need(report == {'state': 'RECOVERED', 'effectCount': 1}, 'RECOVERY_DUPLICATION_OR_STATE_FAILED')
        need((run / 'synthetic-effect.once').read_text() == operation, 'EFFECT_MISMATCH')
        result['independentProcessRecovery'] = 'PASS'
        result['duplicateRecovery'] = 'PASS_NO_SECOND_EFFECT'

        stage = 'SYNCHRONIZED_SAME_CLIENT_LOCK_TEST'
        holder = '''import fcntl,sys,json
with open(sys.argv[1],'a+b') as f:
 fcntl.flock(f,fcntl.LOCK_EX)
 print('LOCK_HELD',flush=True)
 sys.stdin.readline()
 fcntl.flock(f,fcntl.LOCK_UN)
 print('LOCK_RELEASED',flush=True)
'''
        p = subprocess.Popen([sys.executable, '-c', holder, str(run / 'recovery.lock')], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        children.append(p)
        need(select.select([p.stdout], [], [], 10)[0], 'LOCK_HOLDER_HANDSHAKE_TIMEOUT')
        need(p.stdout.readline().strip() == 'LOCK_HELD', 'LOCK_HOLDER_NOT_CONFIRMED')
        # An independent open succeeds before testing lock, distinguishing open permission denial.
        with open(run / 'recovery.lock', 'r+b') as contender:
            try:
                fcntl.flock(contender, fcntl.LOCK_EX | fcntl.LOCK_NB)
            except OSError as e:
                need(e.errno in (errno.EACCES, errno.EAGAIN), 'UNEXPECTED_LOCK_ERROR')
                result['lockConflictErrno'] = e.errno
            else:
                raise RuntimeError('LOCK_NOT_EXCLUSIVE')
        concurrent = subprocess.run([sys.executable, '-c', recovery, str(run), operation], capture_output=True, text=True, timeout=10)
        need(concurrent.returncode != 0 and ('BlockingIOError' in concurrent.stderr or 'PermissionError' in concurrent.stderr), 'CONCURRENT_RECOVERY_CONFLICT_NOT_CONFIRMED')
        p.stdin.write('RELEASE\n'); p.stdin.flush()
        out, err = p.communicate(timeout=10)
        need(p.returncode == 0 and 'LOCK_RELEASED' in out, 'LOCK_RELEASE_FAILED')
        with open(run / 'recovery.lock', 'r+b') as contender:
            fcntl.flock(contender, fcntl.LOCK_EX | fcntl.LOCK_NB)
            fcntl.flock(contender, fcntl.LOCK_UN)
        result['sameClientProcessLocking'] = 'PASS_HANDSHAKE_OPEN_CONFLICT_RELEASE_REACQUIRE'
        result['concurrentRecoverySameClient'] = 'PASS'

        stage = 'ATOMIC_RENAME_OBSERVATION'
        # Readers see old/new complete 4-KiB records in one mount; not a distributed durability proof.
        write_new(run / 'rename.target', b'A' * 4096)
        reader = '''import sys
from pathlib import Path
r=Path(sys.argv[1]); print('READER_READY',flush=True); sys.stdin.readline()
for i in range(500):
 b=(r/'rename.target').read_bytes()
 assert b in (b'A'*4096,b'B'*4096)
print('COMPLETE_RECORDS_ONLY',flush=True)
'''
        p = subprocess.Popen([sys.executable, '-c', reader, str(run)], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        children.append(p)
        need(select.select([p.stdout], [], [], 10)[0] and p.stdout.readline().strip() == 'READER_READY', 'RENAME_READER_NOT_READY')
        p.stdin.write('START\n'); p.stdin.flush()
        for i in range(30):
            write_new(run / 'rename.owned.tmp', (b'A' if i % 2 else b'B') * 4096)
            os.replace(run / 'rename.owned.tmp', run / 'rename.target')
        out, err = p.communicate(timeout=15)
        need(p.returncode == 0 and 'COMPLETE_RECORDS_ONLY' in out, 'PARTIAL_RENAME_READ')
        result['renameObservation'] = 'PASS_500_READS_30_REPLACES_SAME_CLIENT'
        result['renameOverlapGuaranteed'] = False

        stage = 'CORRUPT_AND_PARTIAL_VALIDATION'
        write_new(run / 'corrupt.json', b'{"state":')
        need(not valid(run / 'corrupt.json', operation), 'CORRUPT_NOT_REJECTED')
        write_new(run / 'invalid.json', json.dumps(dict(prepared, state='UNKNOWN')).encode())
        need(not valid(run / 'invalid.json', operation), 'INVALID_STATE_NOT_REJECTED')
        write_new(run / 'interrupted.owned.tmp', b'{')
        need(valid(run / 'journal.json', operation), 'PARTIAL_TEMP_DAMAGED_CANONICAL')
        # Only this run's known temporary file is removed; corrupt fixtures remain for evidence.
        (run / 'interrupted.owned.tmp').unlink()
        need(not (run / 'journal.owned.tmp').exists() and not (run / 'rename.owned.tmp').exists(), 'TEMP_NOT_CONSUMED')
        result.update(corruptionDetection='PASS', interruptedTempHandling='PASS_CANONICAL_UNCHANGED',
                      ownedTempCleanup='PASS', finalState=json.loads((run / 'journal.json').read_bytes())['state'],
                      reportedDirectoryMode=oct(stat.S_IMODE(run.stat().st_mode)),
                      reportedFileMode=oct(stat.S_IMODE((run / 'journal.json').stat().st_mode)),
                      crashDurability='NOT_TESTED_PROCESS_EXIT_ONLY', status='COMPLETED_SCOPED_SYNTHETIC_CHECKS')
        write_new(run / 'result.json', json.dumps(result, indent=2).encode())
        print(json.dumps(result))
    except BaseException as e:
        # Do not repair or rerun ambiguous test operations.
        result.update(status='STOP_KEEP_ARTIFACTS', stage=stage, errorType=type(e).__name__,
                      errorCategory=str(e) if type(e) is RuntimeError else 'UNEXPECTED_OS_OR_TEST_FAILURE')
        if run:
            try: write_new(run / 'stop.json', json.dumps(result, indent=2).encode())
            except BaseException: pass
        print(json.dumps(result))
    finally:
        for p in children:
            if p.poll() is None:
                # Release only this test's owned helper; no existing process is touched.
                try: p.stdin.write('RELEASE\n'); p.stdin.flush(); p.communicate(timeout=3)
                except BaseException: p.terminate()


if __name__ == '__main__':
    main()
