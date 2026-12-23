#PrePoMax Python Script
# PrePoMax.com -f curved_covers.brep -u MM_TON_S_C --script Test_Model_Meshing_Curved_Round_Profiles_Shields.py -g No -x Yes -w <dir> --timeout 5400
#Expected process exit code 0.

import os
import runpy
import sys

directory = os.path.dirname(os.path.abspath(sys.argv[0]))
checks = runpy.run_path(os.path.join(directory, "Check_Curved_Profiles.py"))
checks["check_profiles"](pmx, directory, "covers", "shields")
print("TEST PASSED")
