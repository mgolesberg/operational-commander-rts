import ctypes
import os
import pathlib
import sys
from ctypes import c_char_p, c_int, c_void_p

runtime = pathlib.Path(r"D:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Data\MonoBleedingEdge")
profile = runtime / "lib/mono/unityjit-win32"
os.environ["MONO_PATH"] = os.pathsep.join((str(profile), str(profile / "Facades")))
os.environ["MONO_CFG_DIR"] = str(runtime / "etc")
mono = ctypes.CDLL(str(runtime / "EmbedRuntime/mono-2.0-bdwgc.dll"))
mono.mono_set_dirs.argtypes = [c_char_p, c_char_p]
mono.mono_set_dirs.restype = None
mono.mono_jit_init_version.argtypes = [c_char_p, c_char_p]
mono.mono_jit_init_version.restype = c_void_p
mono.mono_domain_assembly_open.argtypes = [c_void_p, c_char_p]
mono.mono_domain_assembly_open.restype = c_void_p
mono.mono_jit_exec.argtypes = [c_void_p, c_void_p, c_int, ctypes.POINTER(c_char_p)]
mono.mono_jit_exec.restype = c_int
mono.mono_set_dirs(os.fsencode(runtime / "lib"), os.fsencode(runtime / "etc"))
domain = mono.mono_jit_init_version(b"CrucibleBenchmark", b"v4.0.30319")
if not domain:
    raise RuntimeError("Mono did not initialize.")
args = [os.fsencode(arg) for arg in sys.argv[1:]]
assembly = mono.mono_domain_assembly_open(domain, args[0])
if not assembly:
    raise RuntimeError("Mono could not open the benchmark.")
argv = (c_char_p * len(args))(*args)
sys.exit(mono.mono_jit_exec(domain, assembly, len(args), argv))
