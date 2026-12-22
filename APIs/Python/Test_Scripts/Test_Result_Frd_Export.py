#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Round trips the CalculiX results made by Test_Analysis.py through a saved PMX and an exported ASCII FRD.
#The "Save results in .pmx" setting must be enabled, as it is by default.
#A hidden child session can replace the document and report what each API call recorded in its history.
#
#  PrePoMax.com -f PyTest_Job.frd --script Test_Result_Frd_Export.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import json
import os
import shutil
import subprocess
import sys
import tempfile
import time


SNAPSHOT_SOURCE = """
import json

def snapshot(result):
    nodes = result.mesh.nodes.get_data()
    elements = result.mesh.elements.get_data()
    fields = {}
    steps = {}
    for step in result.steps:
        for increment in step.increments:
            increment_key = '%s/%s' % (step.id, increment.id)
            steps[increment_key] = increment.step_time
            for field in increment.fields:
                for component in field.components:
                    data = component.get_data()
                    key = '/'.join((increment_key, field.name, component.name))
                    fields[key] = dict(zip(data.ids, map(float, data.values)))
    return {
        'coordinates': dict(zip(nodes.ids, (list(map(float, row)) for row in nodes.coordinates))),
        'elements': {i: elements.get_node_ids(i).to_array() for i in elements.ids},
        'steps': steps,
        'fields': fields,
        'unit_system': result.unit_system,
    }

print(json.dumps(snapshot(pmx.results.current), allow_nan=False))
"""


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


class Client:
    def __init__(self, process):
        self.request_id = 0
        deadline = time.monotonic() + 60
        while time.monotonic() < deadline:
            check(process.poll() is None, "the child exited during startup")
            try:
                self.pipe = open(r"\\.\pipe\PrePoMax." + str(process.pid), "r+b", buffering=0)
                return
            except OSError:
                time.sleep(0.1)
        raise Exception("TEST FAILED: the child did not open its automation pipe")

    def call(self, method, parameters=None):
        self.request_id += 1
        request = {"jsonrpc": "2.0", "id": self.request_id, "method": method}
        if parameters is not None:
            request["params"] = parameters
        self.pipe.write((json.dumps(request) + "\n").encode("utf-8"))
        raw = self.pipe.readline()
        check(raw, "the child closed its automation pipe during " + method)
        response = json.loads(raw)
        check(response.get("id") == self.request_id and "error" not in response,
              method + " returned " + str(response))
        return response["result"]

    def wait_until_idle(self):
        deadline = time.monotonic() + 60
        while time.monotonic() < deadline:
            status = self.call("status")
            if status["isIdle"]:
                return
            time.sleep(0.1)
        raise Exception("TEST FAILED: the child stayed busy: " + status["busyReason"])

    def run(self, source):
        result = self.call("exec", {"source": source, "record": "commands"})
        check(not result["failed"], source + "\n" + result["error"])
        return result

    def snapshot(self):
        return json.loads(self.run(SNAPSHOT_SOURCE)["output"])

    def check_refused(self, source, expected_text):
        before = self.call("status")["model"]["commandCount"]
        result = self.call("exec", {"source": source, "record": "commands"})
        check(result["failed"] and "PythonAPIException:" in result["error"] and
              expected_text.casefold() in result["error"].casefold(),
              source + " returned " + str(result))
        check(result["recordedCommands"] == [] and self.call("status")["model"]["commandCount"] == before,
              source + " recorded a command")


def compare_numbers(expected, actual, scale, label):
    # FRD writes fixed-width scientific notation. Derived components can also amplify rounding by cancellation.
    check(abs(expected - actual) <= 6e-6 * max(abs(expected), scale),
          "%s changed from %.12g to %.12g" % (label, expected, actual))


def compare_results(expected, actual):
    check(expected["elements"] == actual["elements"], "element IDs or connectivity changed")
    check(expected["unit_system"] == actual["unit_system"], "the result unit system changed")
    check(expected["coordinates"].keys() == actual["coordinates"].keys(), "mesh node IDs changed")
    for node, expected_point in expected["coordinates"].items():
        point = actual["coordinates"][node]
        check(len(expected_point) == len(point) == 3, "the coordinates must have three components")
        for axis in range(3):
            compare_numbers(expected_point[axis], point[axis], 0, "node %s coordinate %d" % (node, axis))
    check(expected["steps"].keys() == actual["steps"].keys(), "step or increment IDs changed")
    for key, step_time in expected["steps"].items():
        compare_numbers(step_time, actual["steps"][key], 0, "time at " + key)
    check(expected["fields"].keys() == actual["fields"].keys(),
          "field components changed: " + str(expected["fields"].keys() ^ actual["fields"].keys()))
    for key, values in expected["fields"].items():
        actual_values = actual["fields"][key]
        check(values.keys() == actual_values.keys(), "field node IDs changed for " + key)
        scale = max(abs(value) for value in values.values())
        for node, value in values.items():
            compare_numbers(value, actual_values[node], scale, key + " at node " + node)


def test_round_trip(client, directory, source):
    expected = client.snapshot()
    check(expected["coordinates"] and expected["elements"] and expected["steps"], "the original result is empty")
    check(any("/DISP/U3" in key and min(values.values()) < 0 for key, values in expected["fields"].items()),
          "the original result must contain the cube's loaded displacement")
    client.run("pmx.save('results.pmx')")
    check(os.path.isfile(os.path.join(directory, "results.pmx")), "the PMX was not saved")
    os.remove(source)
    client.run("pmx.open('results.pmx')")
    check(client.snapshot() == expected, "the reopened PMX did not preserve the original result")
    source_name = client.run("print(pmx.results.current.name)")["output"].strip()
    #
    client.check_refused("pmx.export_frd('wrong.inp')", ".frd")
    client.check_refused("pmx.export_frd('missing.frd', result_name='MissingResult')", "result_name")
    for name in ("wrong.inp", "missing.frd"):
        check(not os.path.exists(os.path.join(directory, name)), "a refused export created " + name)
    #
    result = client.run("pmx.export_frd('round_trip.frd')")
    check(len(result["recordedCommands"]) == 1, "an FRD export must record one command")
    client.run("pmx.save('with_export.pmx')")
    client.run("pmx.open('with_export.pmx')")
    journal = client.call("history", {"include_journal": True})["journal"]["source"]
    check("pmx.export_frd(" in journal and "round_trip.frd" in journal and "result_name=" in journal,
          "the saved export did not retain its journal call: " + journal)
    with open(os.path.join(directory, "round_trip.frd"), encoding="ascii") as exported:
        records = exported.readlines()
    check(records[-1].strip() == "9999", "the ASCII FRD must end with the 9999 record")
    client.run("pmx.results.open('round_trip.frd')")
    compare_results(expected, client.snapshot())
    #
    # Give the current result a different mesh so the named export must select the saved source.
    first_node = next(i for i, line in enumerate(records) if line.startswith("    2C")) + 1
    record = records[first_node]
    check(record.startswith(" -1"), "the node dataset must start with a node")
    node_id = str(int(record[3:13]))
    x = float(record[13:25]) + 0.125
    records[first_node] = record[:13] + ("%12.5E" % x) + record[25:]
    with open(os.path.join(directory, "other.frd"), "w", encoding="ascii") as other:
        other.writelines(records)
    client.run("pmx.results.open('other.frd')")
    other_name = client.run("print(pmx.results.current.name)")["output"].strip()
    check(other_name != source_name and client.snapshot()["coordinates"][node_id][0] == x,
          "the alternate result did not load with its different mesh")
    client.run("pmx.export_frd('named.frd', result_name=%r)" % source_name.swapcase())
    current_name = client.run("print(pmx.results.current.name)")["output"].strip()
    check(current_name == other_name, "an export of another result changed the current result")
    client.run("pmx.results.open('named.frd')")
    compare_results(expected, client.snapshot())
    #
    client.run("pmx.results.clear()")
    client.check_refused("pmx.export_frd('no_result.frd')", "no current result")
    check(not os.path.exists(os.path.join(directory, "no_result.frd")), "a refused export created a file")


def main():
    with tempfile.TemporaryDirectory(prefix="pytest_frd_export_") as directory:
        source = os.path.join(directory, "source.frd")
        shutil.copyfile(os.path.join(pmx.work_directory, "PyTest_Job.frd"), source)
        with open(os.path.join(directory, "child.log"), "w", encoding="utf-8") as log:
            process = subprocess.Popen([sys.executable, "-f", source, "-u", "MM_TON_S_C",
                                        "--rpc", "On", "-g", "No", "--noSettingsSave",
                                        "--timeout", "180", "-w", directory],
                                       stdout=log, stderr=subprocess.STDOUT,
                                       creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            try:
                client = Client(process)
                try:
                    client.wait_until_idle()
                    test_round_trip(client, directory, source)
                    client.call("exit", {"discard_changes": True})
                finally:
                    client.pipe.close()
                check(process.wait(timeout=30) == 0, "the child did not exit cleanly")
            finally:
                if process.poll() is None:
                    process.kill()
                    process.wait()
    print("TEST PASSED")


main()
